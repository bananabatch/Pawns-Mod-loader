// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace Pawns.Android.Builder;

/// <summary>Downloads. Only over https, and a connection that breaks or stands still is made again where it was.</summary>
sealed class Web : IDisposable
{
    readonly HttpClient http;

    /// <summary>How long nothing may arrive before the connection counts as broken.</summary>
    public TimeSpan StallLimit { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>How often in a row to try without getting a single byte. The waits between them are 1, 2, 4 and 8 of these.</summary>
    public int Tries { get; init; } = 5;
    public TimeSpan FirstWait { get; init; } = TimeSpan.FromSeconds(1);

    /// <param name="handler">Another connection, for tests.</param>
    public Web(HttpMessageHandler? handler = null)
    {
        http = new HttpClient(handler ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(20) }) { Timeout = Timeout.InfiniteTimeSpan }; // StallLimit does this better
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PawnsModLoader");
    }

    public void Dispose() => http.Dispose();

    /// <summary>A small file as a whole.</summary>
    public async Task<byte[]> Get(string url, int most, CancellationToken cancel)
    {
        for (int failed = 0; ;)
        {
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                limit.CancelAfter(StallLimit);
                using HttpResponseMessage answer = await Send(url, null, limit.Token);
                using Stream body = await answer.Content.ReadAsStreamAsync(limit.Token);
                var all = new MemoryStream();
                var buffer = new byte[16384];
                for (int n; (n = await body.ReadAsync(buffer, limit.Token)) > 0;)
                {
                    all.Write(buffer, 0, n);
                    if (all.Length > most) throw new InvalidDataException("the site's answer is too long");
                }
                return all.ToArray();
            }
            catch (Exception e) when (IsBroken(e, cancel))
            {
                await WaitOrGiveUp(++failed, e, cancel);
            }
        }
    }

    /// <summary>A big file on a site, to be read in parts.</summary>
    public RemoteFile Open(string url, long size) => new(this, url, size);

    async Task<HttpResponseMessage> Send(string url, RangeHeaderValue? range, CancellationToken cancel)
    {
        if (!url.StartsWith("https://", StringComparison.Ordinal)) throw new InvalidOperationException("downloads are only allowed over https");
        using var ask = new HttpRequestMessage(HttpMethod.Get, url);
        ask.Headers.Range = range;
        HttpResponseMessage answer = await http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (answer.IsSuccessStatusCode) return answer;
        int code = (int)answer.StatusCode;
        answer.Dispose();
        // Busy or in trouble for a moment: worth another try. Anything else stays the way it is.
        if (code >= 500 || answer.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests) throw new HttpRequestException($"the site answered with error {code}");
        throw new PatcherException($"{new Uri(url).Host} doesn't hand out a file the patcher needs (error {code}).", "Try again later. If it stays like this, look for a newer version of the patcher.");
    }

    static bool IsBroken(Exception e, CancellationToken cancel) =>
        !cancel.IsCancellationRequested && e is HttpRequestException or OperationCanceledException or IOException;

    async Task WaitOrGiveUp(int failed, Exception e, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (failed >= Tries) throw new PatcherException("The connection to the download site doesn't work right now.", "Check your internet connection and try again. What has been downloaded so far is kept.", e);
        await Task.Delay(FirstWait * (1 << (failed - 1)), cancel);
    }

    /// <summary>One version of one file on a site. When the site swaps it for another in between, reading stops.</summary>
    public sealed class RemoteFile(Web web, string url, long size)
    {
        string? tag;

        public long Size => size;
        Web Owner => web;

        public async Task<byte[]> Read(long from, int count, CancellationToken cancel)
        {
            var data = new byte[count];
            await using Stream part = Part(from, count);
            await part.ReadExactlyAsync(data, cancel);
            return data;
        }

        /// <summary>A part of the file as a stream that keeps going after a broken connection.</summary>
        public Stream Part(long from, long count) => new PartStream(this, from, count);

        async Task<HttpResponseMessage> Ask(long from, long to, CancellationToken cancel)
        {
            HttpResponseMessage answer = await web.Send(url, new RangeHeaderValue(from, to - 1), cancel);
            try
            {
                if (answer.StatusCode != HttpStatusCode.PartialContent || answer.Content.Headers.ContentRange is not { } range)
                {
                    // Some sites and proxies send the whole file whatever was asked for. That is only good when the whole file was wanted.
                    if (answer.StatusCode != HttpStatusCode.OK || from != 0 || answer.Content.Headers.ContentLength != size)
                        throw new PatcherException("The download site doesn't hand out parts of files any more.", "Look for a newer version of the patcher.");
                }
                else if (range.From != from || (range.HasLength && range.Length != size)) throw Changed();
                string? now = answer.Headers.ETag?.Tag;
                if (tag != null && now != null && now != tag) throw Changed();
                tag ??= now;
                return answer;
            }
            catch
            {
                answer.Dispose();
                throw;
            }
        }

        static PatcherException Changed() => new("The file on the download site just changed. There is probably a new game version.", "Try again in a few minutes.");

        sealed class PartStream(RemoteFile file, long start, long length) : Stream
        {
            HttpResponseMessage? answer;
            Stream? body;
            long at;
            int failed;

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
            {
                buffer = buffer[..(int)Math.Min(buffer.Length, length - at)];
                if (buffer.Length == 0) return 0;
                for (; ; )
                {
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    limit.CancelAfter(file.Owner.StallLimit);
                    try
                    {
                        if (body == null)
                        {
                            answer = await file.Ask(start + at, start + length, limit.Token);
                            body = await answer.Content.ReadAsStreamAsync(limit.Token);
                        }
                        int n = await body.ReadAsync(buffer, limit.Token);
                        if (n == 0) throw new IOException("the connection ended too early");
                        at += n;
                        failed = 0;
                        return n;
                    }
                    catch (Exception e) when (IsBroken(e, cancel))
                    {
                        Drop();
                        await file.Owner.WaitOrGiveUp(++failed, e, cancel);
                    }
                }
            }

            void Drop()
            {
                body?.Dispose();
                answer?.Dispose();
                body = null;
                answer = null;
            }

            protected override void Dispose(bool disposing)
            {
                Drop();
                base.Dispose(disposing);
            }

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancel) => ReadAsync(buffer.AsMemory(offset, count), cancel).AsTask();
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => length;
            public override long Position { get => at; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}

// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace BuilderTest;

/// <summary>The download sites as a pretend connection to files on this computer, which can break in every way a real one does.</summary>
sealed class PretendSite : HttpMessageHandler
{
    /// <summary>Which build of the game the files are from that the tests were given.</summary>
    public static string Commit { get; set; } = "";
    public static string Version { get; set; } = "";

    public required string Apk { get; set; }
    public required string PcZip { get; set; }
    public required string Runtime { get; init; }

    public string PcCommit { get; set; } = Commit;
    /// <summary>The connection ends after this many bytes, every time.</summary>
    public long CutAfter { get; set; } = long.MaxValue;
    /// <summary>The next connections stay open, but nothing comes any more after a while.</summary>
    public int Stalls { get; set; }
    /// <summary>The next answers are this error.</summary>
    public (int Times, HttpStatusCode Code) Errors { get; set; }
    public bool NoParts { get; set; }
    /// <summary>The site swaps its files after this many answers.</summary>
    public int NewVersionAfter { get; set; } = int.MaxValue;
    public bool WrongBytes { get; set; }
    /// <summary>Milliseconds between two pieces.</summary>
    public int Slow { get; set; }

    public int Answers { get; private set; }
    public long Served;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage ask, CancellationToken cancel)
    {
        await Task.Yield();
        string url = ask.RequestUri!.ToString();
        if (Errors.Times > 0)
        {
            Errors = (Errors.Times - 1, Errors.Code);
            return new HttpResponseMessage(Errors.Code);
        }
        if (url.EndsWith("latest.json")) return new HttpResponseMessage { Content = new StringContent(Latest()) };
        string file = url.EndsWith("/android") ? Apk : url.EndsWith("/windows") ? PcZip : url.EndsWith(".nupkg") ? Runtime : throw new InvalidOperationException("asked for " + url);
        Answers++;
        long size = new FileInfo(file).Length, from = ask.Headers.Range is { } r && !NoParts ? (long)System.Linq.Enumerable.First(r.Ranges).From! : 0,
            to = ask.Headers.Range is { } r2 && !NoParts ? (long)System.Linq.Enumerable.First(r2.Ranges).To! + 1 : size;
        var answer = new HttpResponseMessage(NoParts ? HttpStatusCode.OK : HttpStatusCode.PartialContent) { Content = new StreamContent(new Line(this, file, from, to, Stalls > 0)) };
        if (Stalls > 0) Stalls--;
        answer.Content.Headers.ContentLength = to - from;
        if (!NoParts) answer.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, to - 1, size);
        answer.Headers.ETag = new EntityTagHeaderValue(Answers > NewVersionAfter ? "\"new\"" : "\"old\"");
        return answer;
    }

    string Latest()
    {
        string Entry(string file, string commit) => $$$"""{"fileName":"X-arm64.apk","commit":"{{{commit}}}","sha256":"{{{Sum(file)}}}","sizeBytes":{{{new FileInfo(file).Length}}}}""";
        return $$$"""{"version":"{{{Version}}}","platforms":{"android":{{{Entry(Apk, Commit)}}},"windows":{{{Entry(PcZip, PcCommit)}}}}}""";
    }

    static readonly Dictionary<string, string> sums = new();
    static string Sum(string file)
    {
        if (sums.TryGetValue(file, out string? sum)) return sum;
        using FileStream s = File.OpenRead(file);
        return sums[file] = Convert.ToHexStringLower(SHA256.HashData(s));
    }

    sealed class Line(PretendSite site, string file, long from, long to, bool stalls) : Stream
    {
        readonly FileStream source = new(file, FileMode.Open, FileAccess.Read, FileShare.Read) { Position = from };
        long sent;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
        {
            await Task.Yield();
            if (stalls && sent > 100_000) await Task.Delay(Timeout.Infinite, cancel);
            if (site.Slow > 0) await Task.Delay(site.Slow, cancel);
            if (sent >= site.CutAfter) throw new IOException("cut off");
            int n = source.Read(buffer.Span[..(int)Math.Min(buffer.Length, Math.Min(to - source.Position, site.CutAfter - sent))]);
            if (site.WrongBytes && n > 0) buffer.Span[0] ^= 1;
            sent += n;
            Interlocked.Add(ref site.Served, n);
            return n;
        }

        protected override void Dispose(bool disposing) => source.Dispose();
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancel) => ReadAsync(buffer.AsMemory(offset, count), cancel).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

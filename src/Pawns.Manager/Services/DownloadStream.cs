// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Pawns.Manager.Services;

/// <summary>How much of a download has arrived, in bytes. Some servers don't say how much there is.</summary>
public readonly record struct Arrived(long Bytes, long? Total)
{
    public double? Part => Total > 0 ? Math.Min(1, (double)Bytes / Total.Value) : null;

    public override string ToString() => Total > 0 ? $"{Megabytes(Bytes)} of {Megabytes(Total.Value)} MB" : $"{Megabytes(Bytes)} MB";

    static string Megabytes(long bytes) => (bytes / 1e6).ToString(bytes < 10_000_000 ? "0.0" : "0");
}

/// <summary>A download that says how far it is, and that gives up when nothing arrives any more. A slow one may take as long as it needs.</summary>
sealed class DownloadStream(HttpResponseMessage response, Stream source, IProgress<Arrived>? progress) : Stream
{
    static readonly TimeSpan patience = TimeSpan.FromSeconds(30);

    long bytes, lastReport;

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(patience);
        int read;
        try { read = await source.ReadAsync(buffer, limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new IOException("Nothing arrived for 30 seconds, so the download was stopped. Check your internet connection and try again.");
        }
        catch (IOException e) { throw new IOException("The connection broke before the download was finished. Try again.", e); }
        bytes += read;
        if (progress != null && (read == 0 || Environment.TickCount64 - lastReport >= 100))
        {
            lastReport = Environment.TickCount64;
            progress.Report(new Arrived(bytes, response.Content.Headers.ContentLength));
        }
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancel) => ReadAsync(buffer.AsMemory(offset, count), cancel).AsTask();
    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    protected override void Dispose(bool disposing)
    {
        if (disposing) { source.Dispose(); response.Dispose(); }
        base.Dispose(disposing);
    }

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

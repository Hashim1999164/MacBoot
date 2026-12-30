using System.IO.Pipes;

namespace MacBoot.Installer.Tests;

/// <summary>One end of a two-way connection, made of two one-way pipes.</summary>
internal sealed class Duplex(Stream input, Stream output) : Stream
{
    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    /// <summary>
    /// What the window writes behaves as on Windows, without a buffer. The other way has one: here, both sides share one
    /// process and one log, so what the window notes goes back to it, and without a buffer it would wait for itself.
    /// </summary>
    public static (Duplex Window, Duplex Worker) CreatePair()
    {
        var toWorker = new UnbufferedPipe();
        var toWindow = new AnonymousPipeServerStream(PipeDirection.In);
        return (new Duplex(toWindow, toWorker), new Duplex(toWorker, new AnonymousPipeClientStream(PipeDirection.Out, toWindow.ClientSafePipeHandle)));
    }

    public override void Flush() => output.Flush();

    public override int Read(byte[] buffer, int offset, int count) => input.Read(buffer, offset, count);

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => input.ReadAsync(buffer, cancellationToken);

    public override void Write(byte[] buffer, int offset, int count) => output.Write(buffer, offset, count);

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        output.Dispose();
        input.Dispose();
        base.Dispose(disposing);
    }
}

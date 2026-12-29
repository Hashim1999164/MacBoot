using System.IO.Pipes;

namespace MacBoot.Installer.Tests;

/// <summary>One end of a two-way connection, made of two one-way pipes.</summary>
internal sealed class Duplex(PipeStream input, PipeStream output) : Stream
{
    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public static (Duplex Window, Duplex Worker) CreatePair()
    {
        var toWorker = new AnonymousPipeServerStream(PipeDirection.Out);
        var toWindow = new AnonymousPipeServerStream(PipeDirection.In);
        return (new Duplex(toWindow, toWorker), new Duplex(new AnonymousPipeClientStream(PipeDirection.In, toWorker.ClientSafePipeHandle),
            new AnonymousPipeClientStream(PipeDirection.Out, toWindow.ClientSafePipeHandle)));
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

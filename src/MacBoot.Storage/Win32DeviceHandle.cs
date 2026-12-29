using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace MacBoot.Storage;

/// <summary>An open Windows device, read and written without buffering.</summary>
[SupportedOSPlatform("windows10.0")]
internal sealed unsafe class Win32DeviceHandle(SafeFileHandle handle) : IDeviceHandle
{
    // Unbuffered transfers need memory that starts at a multiple of the sector size, which .NET arrays don't promise.
    // Source: https://learn.microsoft.com/windows/win32/fileio/file-buffering
    private const int TransferSize = 1 << 20;
    private const int Alignment = 4096;
    private readonly Lock _lock = new();
    private byte* _transfer;

    ~Win32DeviceHandle() => NativeMemory.AlignedFree(_transfer);

    public byte[] Ask(uint code, ReadOnlySpan<byte> question, int maxAnswer)
    {
        var answer = new byte[maxAnswer];
        return PInvoke.DeviceIoControl(handle, code, question, answer, out var size, null) ? answer[..(int)size] : throw Win32DiskApi.LastError();
    }

    public void Read(long offset, Span<byte> buffer)
    {
        lock (_lock)
        {
            while (buffer.Length > 0)
            {
                var count = Math.Min(buffer.Length, TransferSize);
                var position = Position(offset);
                uint done;
                if (!PInvoke.ReadFile((HANDLE)handle.DangerousGetHandle(), Transfer(), (uint)count, &done, &position))
                {
                    throw Win32DiskApi.LastError();
                }

                RequireAll(count, done, WindowsError.ReadFault);
                new ReadOnlySpan<byte>(_transfer, count).CopyTo(buffer);
                offset += count;
                buffer = buffer[count..];
            }
        }
    }

    public void Write(long offset, ReadOnlySpan<byte> data)
    {
        lock (_lock)
        {
            while (data.Length > 0)
            {
                var count = Math.Min(data.Length, TransferSize);
                data[..count].CopyTo(new Span<byte>(Transfer(), count));
                var position = Position(offset);
                uint done;
                if (!PInvoke.WriteFile((HANDLE)handle.DangerousGetHandle(), _transfer, (uint)count, &done, &position))
                {
                    throw Win32DiskApi.LastError();
                }

                RequireAll(count, done, WindowsError.WriteFault);
                offset += count;
                data = data[count..];
            }
        }
    }

    public void Flush()
    {
        if (!PInvoke.FlushFileBuffers(handle))
        {
            throw Win32DiskApi.LastError();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            handle.Dispose();
            NativeMemory.AlignedFree(_transfer);
            _transfer = null;
        }

        GC.SuppressFinalize(this);
    }

    private static NativeOverlapped Position(long offset) => new() { OffsetLow = (int)offset, OffsetHigh = (int)(offset >> 32) };

    private static void RequireAll(int expected, uint done, int error)
    {
        if (done != expected)
        {
            throw new Win32Exception(error, $"Only {done} of {expected} bytes were transferred.");
        }
    }

    private byte* Transfer()
    {
        ObjectDisposedException.ThrowIf(handle.IsClosed, this);
        return _transfer = _transfer is null ? (byte*)NativeMemory.AlignedAlloc(TransferSize, Alignment) : _transfer;
    }
}

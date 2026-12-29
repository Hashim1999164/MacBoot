using System.Text.Json;
using System.Text.Json.Serialization;
using MacBoot.Core;
using MacBoot.Core.Drives;

namespace MacBoot.Installer;

/// <summary>What the user confirmed: this installer, on this drive.</summary>
public sealed record InstallerRequest(string Installer, DriveIdentity Drive)
{
    /// <summary>More than the longest path Windows allows, with every character written as "\uXXXX".</summary>
    internal const int MaxLength = 256 * 1024;

    /// <summary>Sends this as one line. JSON writes a line break inside a text as "\n", so there's never a second one.</summary>
    internal void Send(Stream worker)
    {
        worker.Write([.. JsonSerializer.SerializeToUtf8Bytes(this, WorkerJson.Default.InstallerRequest), (byte)'\n']);
        worker.Flush();
    }

    /// <summary>Reads one line and nothing behind it, because the next byte already means "stop".</summary>
    internal static InstallerRequest Receive(Stream window)
    {
        var line = new MemoryStream();
        for (int next; (next = window.ReadByte()) != '\n'; line.WriteByte((byte)next))
        {
            if (next < 0 || line.Length == MaxLength)
            {
                throw new InvalidDataException("The request ends too early or is too long.");
            }
        }

        // JSON can leave out any part of this, whatever the types promise.
        return JsonSerializer.Deserialize(line.GetBuffer().AsSpan(0, (int)line.Length), WorkerJson.Default.InstallerRequest) is
            { Installer: { Length: > 0 } installer, Drive: { DevicePath.Length: > 0, Serial: not null, Model: not null, Size: > 0 } } request && Path.IsPathFullyQualified(installer)
            ? request
            : throw new InvalidDataException("The request is incomplete.");
    }
}

/// <summary>One line from the worker to the window.</summary>
internal sealed record WorkerMessage
{
    public BuildProgress? Progress { get; init; }

    public string? Log { get; init; }

    public WorkerOutcome? Outcome { get; init; }

    public Problem? Problem { get; init; }

    /// <summary>For the log and the optional technical details.</summary>
    public string? Details { get; init; }
}

internal enum WorkerOutcome
{
    Finished,
    Cancelled,
    Failed,
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(InstallerRequest))]
[JsonSerializable(typeof(WorkerMessage))]
internal sealed partial class WorkerJson : JsonSerializerContext;

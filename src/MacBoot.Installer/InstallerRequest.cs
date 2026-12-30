using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using MacBoot.Core;
using MacBoot.Core.Drives;

namespace MacBoot.Installer;

/// <summary>What the user confirmed: this installer, on this drive.</summary>
/// <param name="Installer">The full path of the package.</param>
/// <param name="Drive">The drive that will be erased.</param>
/// <param name="VolumeNames">The <see cref="DriveFacts.VolumeNames"/> that the user was shown before they agreed.</param>
public sealed record InstallerRequest(string Installer, DriveIdentity Drive, string VolumeNames)
{
    /// <summary>More than the longest path Windows allows and the names of 128 volumes, with every character written as "\uXXXX".</summary>
    internal const int MaxLength = 256 * 1024;

    /// <summary>Sends the length first, so that the worker knows where the request ends and the window's answers begin.</summary>
    internal void Send(Stream worker)
    {
        var request = JsonSerializer.SerializeToUtf8Bytes(this, WorkerJson.Default.InstallerRequest);
        var length = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(length, request.Length);
        worker.Write([.. length, .. request]);
        worker.Flush();
    }

    internal static InstallerRequest Receive(Stream window)
    {
        var length = new byte[sizeof(int)];
        window.ReadExactly(length);
        var size = BinaryPrimitives.ReadInt32LittleEndian(length);
        if (size is <= 0 or > MaxLength)
        {
            throw new InvalidDataException($"A request can't be {size} bytes long.");
        }

        var request = new byte[size];
        window.ReadExactly(request);

        // JSON can leave out any part of this, whatever the types promise.
        return JsonSerializer.Deserialize(request, WorkerJson.Default.InstallerRequest) is
            {
                Installer: { Length: > 0 } installer,
                Drive: { DevicePath.Length: > 0, Serial: not null, Model: not null, Size: > 0 },
                VolumeNames: not null,
            } complete && Path.IsPathFullyQualified(installer)
            ? complete
            : throw new InvalidDataException("The request is incomplete.");
    }
}

/// <summary>One line from the worker to the window.</summary>
internal sealed record WorkerMessage
{
    /// <summary>The worker holds the drive and waits for the window's answer.</summary>
    public bool? HoldsDrive { get; init; }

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

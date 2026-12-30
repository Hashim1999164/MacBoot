namespace MacBoot.UI;

/// <summary>A question before something that can't be undone.</summary>
/// <param name="Drive">The drive it's about, when the user has to look at it closely.</param>
/// <param name="No">The answer that changes nothing. It's what Enter and Esc do.</param>
/// <param name="Yes">The answer that destroys something.</param>
internal sealed record Question(string Title, DriveChoice? Drive, string Text, string? Note, string No, string Yes)
{
    /// <summary>What a screen reader says as soon as the question appears.</summary>
    public string Spoken => Drive is null ? $"{Title} {Text}" : $"{Title} {Drive}. {Text}";

    public static Question Stop { get; } = new(
        "Stop creating the installer?",
        null,
        "The USB drive has been erased already. If you stop now, it won't work as an installer, and its old files don't come back.",
        null,
        "Keep Going",
        "Stop");

    public static Question Erase(DriveChoice drive, InstallerChoice installer) => new(
        "Erase USB drive?",
        drive,
        "All files on this drive will be permanently deleted.",
        $"The drive becomes an installer for {installer.Name}. Windows will ask for permission and show the publisher as unknown, because MacBoot isn't signed yet.",
        "Cancel",
        "Erase and Continue");
}

namespace MacBoot.Installer;

public enum BuildStage
{
    CheckingInstaller,
    PreparingDrive,
    WritingFiles,
    VerifyingDrive,
}

/// <summary>Real bytes, never estimates. A stage without a meaningful size reports a total of zero.</summary>
public readonly record struct BuildProgress(BuildStage Stage, long Done, long Total);

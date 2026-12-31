using System.Globalization;
using MacBoot.Core;
using MacBoot.Downloader;

namespace MacBoot.UI;

/// <summary>One line in the list of installers that Apple offers.</summary>
/// <param name="Existing">How many bytes of it are in the folder already.</param>
internal sealed record InstallerOffer(MacInstaller Installer, long Existing)
{
    public string Name => Installer.Name;

    public string Details => string.Create(CultureInfo.CurrentCulture, $"{ByteSize.Format(Installer.Size)} · Build {Installer.Build} · {Installer.Published:d MMMM yyyy}");

    /// <summary>Which Macs it's for, or how much of it is there. Null if there's nothing to say.</summary>
    public string? Note => this switch
    {
        _ when Existing == Installer.Size => "Already in the folder",
        { Existing: > 0 } => $"Partly downloaded: {ByteSize.Format(Existing)}",
        { Installer.IsForFewMacs: true } => "Only for a few new Mac models",
        { Installer.IsForIntel: false } => "Only for Macs with Apple silicon",
        _ => null,
    };

    /// <summary>What a screen reader says.</summary>
    public string Spoken => $"{(Existing == Installer.Size ? "Use" : Existing > 0 ? "Go on downloading" : "Download")} {Name}, {Details}{(Note is null ? string.Empty : $". {Note}")}";
}

/// <summary>The page with the installers that Apple offers. It asks Apple only when the user opens it.</summary>
internal sealed class CatalogModel(Downloads downloads) : Observable
{
    private IReadOnlyList<MacInstaller> _all = [];

    public IReadOnlyList<InstallerOffer> Offers { get; private set => Set(ref field, value); } = [];

    public bool IsLoading { get; private set => Set(ref field, value); }

    public bool HasOffers { get; private set => Set(ref field, value); }

    public Problem? Problem { get; private set => Set(ref field, value); }

    /// <summary>Where downloads are saved. The window sets this to the user's folder for downloads.</summary>
    public string? Folder
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Show();
            }
        }
    }

    /// <summary>Whether the list has every version, or only the newest one of each macOS.</summary>
    public bool ShowsAll
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Show();
            }
        }
    }

    /// <summary>The words on the button that switches between the two.</summary>
    public string Switch { get; private set => Set(ref field, value); } = "Show older versions";

    public async Task LoadAsync()
    {
        if (IsLoading)
        {
            return;
        }

        if (_all.Count > 0)
        {
            Show();
            return;
        }

        (IsLoading, Problem) = (true, null);
        try
        {
            _all = await Task.Run(() => downloads.List(CancellationToken.None));
        }
        catch (MacBootException error)
        {
            ErrorNotes.Log(error);
            Problem = error.Problem;
        }
        finally
        {
            IsLoading = false;
        }

        Show();
    }

    public void ToggleAll() => ShowsAll = !ShowsAll;

    /// <summary>Also finds out again what's in the folder.</summary>
    private void Show()
    {
        var shown = ShowsAll ? _all : _all.GroupBy(installer => installer.Release).Select(release => release.First());
        Offers = [.. shown.Select(installer => new InstallerOffer(installer, Folder is null ? 0 : downloads.Existing(installer, Folder)))];
        (HasOffers, Switch) = (Offers.Count > 0, ShowsAll ? "Show only the newest" : "Show older versions");
    }
}

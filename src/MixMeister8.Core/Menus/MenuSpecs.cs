namespace MixMeister8.Core.Menus;

/// <summary>
/// MixMeister 8 menu specification (ported from MixMeister Fusion 7.8 docs/spec/menus-fusion.json
/// with native Windows keyboard accelerators).
/// </summary>
public sealed class MenuSpec
{
    public string Title { get; }
    public IReadOnlyList<MenuEntry> Entries { get; }

    public MenuSpec(string title, params MenuEntry[] entries)
    {
        Title = title;
        Entries = entries;
    }
}

public sealed class MenuEntry
{
    public bool IsSeparator { get; init; }
    public string Title { get; init; } = "";
    public string? Action { get; init; }
    public string Shortcut { get; init; } = "";
    public int Tag { get; init; }
    public MenuSpec? Submenu { get; init; }

    public static MenuEntry Sep() => new() { IsSeparator = true };
    public static MenuEntry Item(string title, string? action = null, string shortcut = "", int tag = 0, MenuSpec? submenu = null)
        => new() { Title = title, Action = action, Shortcut = shortcut, Tag = tag, Submenu = submenu };
}

public static class MenuSpecs
{
    public static readonly MenuSpec Main = new("MainMenu",
        MenuEntry.Item("_File", submenu: new MenuSpec("File",
            MenuEntry.Item("Add Files To Library...", "addFilesToLibrary:"),
            MenuEntry.Sep(),
            MenuEntry.Item("New Playlist", "newPlayList:", "Ctrl+N"),
            MenuEntry.Item("Open Playlist...", "openPlayList:", "Ctrl+O"),
            MenuEntry.Item("Append Playlist...", "appendPlayList:"),
            MenuEntry.Item("Open Recent Playlist", submenu: new MenuSpec("Open Recent Playlist",
                MenuEntry.Item("Clear Menu", "clearRecentFiles:"))),
            MenuEntry.Sep(),
            MenuEntry.Item("Save Playlist", "savePlayList:", "Ctrl+S"),
            MenuEntry.Item("Save Playlist As...", "savePlayListAs:", "Ctrl+Shift+S"),
            MenuEntry.Sep(),
            MenuEntry.Item("Export Playlist to File...", "exportPlaylistToFile:"),
            MenuEntry.Item("Burn CD...", "burnCD:"),
            MenuEntry.Sep(),
            MenuEntry.Item("Exit", "exit:", "Alt+F4")
        )),
        MenuEntry.Item("_Edit", submenu: new MenuSpec("Edit",
            MenuEntry.Item("Undo", "undo:", "Ctrl+Z"),
            MenuEntry.Item("Redo", "redo:", "Ctrl+Y"),
            MenuEntry.Sep(),
            MenuEntry.Item("Delete", "delete:", "Del")
        )),
        MenuEntry.Item("_View", submenu: new MenuSpec("View",
            MenuEntry.Item("Library", "viewLibrary:"),
            MenuEntry.Item("Effects", "viewEffects:"),
            MenuEntry.Sep(),
            MenuEntry.Item("Song Slicer", "viewSongSlicer:"),
            MenuEntry.Item("Effects Rack", "viewEffectsRack:"),
            MenuEntry.Sep(),
            MenuEntry.Item("Zoom In", "zoomIn:", "+"),
            MenuEntry.Item("Zoom Out", "zoomOut:", "-"),
            MenuEntry.Sep(),
            MenuEntry.Item("Timeline Ruler", submenu: new MenuSpec("Timeline Ruler",
                MenuEntry.Item("Time", "timelineRulerTime:"),
                MenuEntry.Item("Measures and Beats", "timelineRulerMeasuresAndBeats:"))),
            MenuEntry.Sep(),
            MenuEntry.Item("2 Strips", "view2Strips:"),
            MenuEntry.Item("4 Strips", "view4Strips:"),
            MenuEntry.Item("6 Strips", "view6Strips:"),
            MenuEntry.Item("8 Strips", "view8Strips:"),
            MenuEntry.Sep(),
            MenuEntry.Item("Color Waveforms", "toggleColorWaveforms:"),
            MenuEntry.Sep(),
            MenuEntry.Item("Skin", submenu: new MenuSpec("Skin"))
        )),
        MenuEntry.Item("_Library", submenu: new MenuSpec("Library",
            MenuEntry.Item("Columns", submenu: LibraryColumns),
            MenuEntry.Sep(),
            MenuEntry.Item("Find Similar Tracks", "findSimilarItems:", "Ctrl+F")
        )),
        MenuEntry.Item("_Playback", submenu: new MenuSpec("Playback",
            MenuEntry.Item("Play/Pause", "playPause:", "Space"),
            MenuEntry.Item("Stop", "stop:"),
            MenuEntry.Item("Jog Backward", "jogBackward:"),
            MenuEntry.Item("Jog Forward", "jogForward:"),
            MenuEntry.Sep(),
            MenuEntry.Item("Mix Now", "mixNow:", "F6"),
            MenuEntry.Sep(),
            MenuEntry.Item("Previous Track", "previousTrack:"),
            MenuEntry.Item("Next Track", "nextTrack:"),
            MenuEntry.Sep(),
            MenuEntry.Item("Record Mix...", "recordMix:", "Ctrl+Alt+R")
        )),
        MenuEntry.Item("_Tools", submenu: new MenuSpec("Tools",
            MenuEntry.Item("Transitions", submenu: new MenuSpec("Transitions")),
            MenuEntry.Sep(),
            MenuEntry.Item("Snap To Beat", "snapToBeat:", "Ctrl+Shift+B"),
            MenuEntry.Item("Snap To", submenu: new MenuSpec("Snap To",
                MenuEntry.Item("8 Measures", "snapTo8Measures:"),
                MenuEntry.Item("4 Measures", "snapTo4Measures:"),
                MenuEntry.Item("2 Measures", "snapTo2Measures:"),
                MenuEntry.Item("1 Measure", "snapTo1Measure:"),
                MenuEntry.Item("Half Note", "snapToHalfNote:"),
                MenuEntry.Item("Quarter Note", "snapToQuarterNote:"),
                MenuEntry.Item("Eighth Note", "snapToEighthNote:"),
                MenuEntry.Item("Sixteenth Note", "snapToSixteenthNote:"))),
            MenuEntry.Sep(),
            MenuEntry.Item("Find Similar Tracks", "findSimilarTracks:", "Ctrl+F"),
            MenuEntry.Item("Order Playlist for Harmonic Flow", "orderForFlow:"),
            MenuEntry.Sep(),
            MenuEntry.Item("Add Volume Marker", "addVolumeMarker:", "V"),
            MenuEntry.Item("Add Treble Marker", "addTrebleMarker:", "T"),
            MenuEntry.Item("Add Midrange Marker", "addMidrangeMarker:", "M"),
            MenuEntry.Item("Add Bass Marker", "addBassMarker:", "B"),
            MenuEntry.Sep(),
            MenuEntry.Item("Add Label Marker", "addLabelMarker:", "L"),
            MenuEntry.Item("Add Effects Parameter Marker", "addEffectsParameterMarker:", "E"),
            MenuEntry.Sep(),
            MenuEntry.Item("Add Loop Start Marker", "addLoopStartMarker:", "9"),
            MenuEntry.Item("Add Loop End Marker", "addLoopEndMarker:", "0"),
            MenuEntry.Sep(),
            MenuEntry.Item("Split Segment at Cursor", "splitSegmentAtCursor:", "S"),
            MenuEntry.Item("Reverse", "reverse:"),
            MenuEntry.Sep(),
            MenuEntry.Item("Tweaks...", "tweaks:", "Ctrl+W"),
            MenuEntry.Item("Quick Save Tweak", "quickSaveTweak:", "Ctrl+Shift+W"),
            MenuEntry.Sep(),
            MenuEntry.Item("Audio Output Configuration...", "doAudioSetupDialog:")
        )),
        MenuEntry.Item("_Help", submenu: new MenuSpec("Help",
            MenuEntry.Item("About MixMeister 8", "help:", "F1")
        ))
    );

    public static readonly MenuSpec LibraryColumns = new("Columns",
        MenuEntry.Item("TITLE", "toggleTitle:", tag: 1),
        MenuEntry.Item("ARTIST", "toggleArtist:", tag: 2),
        MenuEntry.Item("BPM", "toggleBpm:", tag: 3),
        MenuEntry.Item("ALBUM", "toggleAlbum:", tag: 4),
        MenuEntry.Item("TIME", "toggleTime:", tag: 5),
        MenuEntry.Item("KEY", "toggleKey:", tag: 6),
        MenuEntry.Item("KEYCODE", "toggleKeyCode:", tag: 7),
        MenuEntry.Item("TWEAKED", "toggleTweaked:", tag: 8),
        MenuEntry.Item("YEAR", "toggleYear:", tag: 9),
        MenuEntry.Item("GENRE", "toggleGenre:", tag: 10),
        MenuEntry.Item("COMPOSER", "toggleComposer:", tag: 11),
        MenuEntry.Item("FILENAME", "toggleFileName:", tag: 12),
        MenuEntry.Item("DATE ADDED", "toggleDateAdded:", tag: 13),
        MenuEntry.Item("RATING", "toggleRating:", tag: 14),
        MenuEntry.Item("COMMENTS", "toggleComments:", tag: 15),
        MenuEntry.Item("TRACK", "toggleTrack:", tag: 16),
        MenuEntry.Item("BITRATE", "toggleBitRate:", tag: 17),
        MenuEntry.Item("LABEL", "toggleLabel:", tag: 18),
        MenuEntry.Item("USER 1", "toggleUser1:", tag: 19),
        MenuEntry.Item("USER 2", "toggleUser2:", tag: 20),
        MenuEntry.Item("PLAYLIST", "togglePlaylist:", tag: 21)
    );

    public static readonly MenuSpec PlaylistColumns = new("Columns",
        MenuEntry.Item("#", "toggleIndex:"),
        MenuEntry.Item("TITLE", "toggleTitle:"),
        MenuEntry.Item("ARTIST", "toggleArtist:"),
        MenuEntry.Item("BPM", "toggleBpm:"),
        MenuEntry.Item("KEY", "toggleKey:"),
        MenuEntry.Item("KEYCODE", "toggleKeyCode:"),
        MenuEntry.Item("TRANSITION", "toggleTransition:"),
        MenuEntry.Item("ALBUM", "toggleAlbum:"),
        MenuEntry.Item("TIME", "toggleTime:"),
        MenuEntry.Item("YEAR", "toggleYear:"),
        MenuEntry.Item("GENRE", "toggleGenre:"),
        MenuEntry.Item("COMPOSER", "toggleComposer:"),
        MenuEntry.Item("FILENAME", "toggleFileName:"),
        MenuEntry.Item("DATE ADDED", "toggleDateAdded:"),
        MenuEntry.Item("RATING", "toggleRating:"),
        MenuEntry.Item("COMMENTS", "toggleComments:"),
        MenuEntry.Item("TRACK", "toggleTrack:"),
        MenuEntry.Item("BITRATE", "toggleBitRate:"),
        MenuEntry.Item("LABEL", "toggleLabel:"),
        MenuEntry.Item("USER 1", "toggleUser1:"),
        MenuEntry.Item("USER 2", "toggleUser2:")
    );
}

# Interface inventory (MixMeister Studio 7.8 nibs)

Generated with `rea decode-interface-builder`. Resource data only: titles, texts, menus, action selectors, and referenced custom classes.

## AddCategoryDlg.nib
**Windows:** Add Category to Catalog
**Custom classes:** AddCategoryController, MmMainWindow
**Texts:** Category Name: · OK · Cancel
**Actions:** cancel:, ok:
**Outlets:** categoryText, initialFirstResponder, o_addCategoryDlg

## AddMusicFilesToLibraryDlg.nib
**Windows:** Add Music Files To The Library
**Custom classes:** MmMainWindow
**Texts:** OK · Add files and/or folders... · Automatically add files by monitoring folders... · Add a single file... · Box · MixMeister supports these music file formats:
      AIFC, AIFF, AIF
      M4A, MP3, WAV · Cancel
**Actions:** cancel:, ok:
**Outlets:** initialFirstResponder, o_addMusicFilesDlg, radioMatrix

## AddToCategoryDlg.nib
**Windows:** Add to Category
**Custom classes:** AddToCategoryController, CategoryDataSource, MmMainWindow
**Texts:** Category Name · 9 · OK · Cancel · New...
**Actions:** cancel:, newCategory:, ok:
**Outlets:** dataSource, o_addToCategoryController, o_addToCategoryDlg, o_tableColumn

## BuyNowDlg.nib
**Windows:** Panel
**Custom classes:** BuyNowController, MmMainWindow
**Texts:** Button
**Actions:** buyFullVersion, continue, downloadOtherProduct
**Outlets:** o_buyNowDlg, o_buyNowImage

## CdBurnerDlg.nib
**Windows:** Panel
**Custom classes:** PlaylistController
**Texts:** Automatically split into tracks · Split into tracks at Label Markers · Radio · Layout Options: · Cancel · Continue
**Actions:** doCancelButtonProc:, doContinueButtonProc:, doLayoutRadioProc:
**Outlets:** o_BurnLayoutDlg

## DeleteCategoryDlg.nib
**Windows:** Delete Category
**Custom classes:** CategoryDataSource, DeleteCategoryController, IdBstrItemFormatter, MmMainWindow
**Texts:** Cancel · OK · Category to Delete:
**Actions:** cancel:, ok:
**Outlets:** dataSource, formatter, o_categoryCombo, o_deleteCategoryDlg

## DeleteLibraryFile.nib
**Windows:** Panel
**Custom classes:** DeleteLibraryFile
**Texts:** Change the Library and leave the file. · Change the Library and delete the file · Radio · You are about to delete one or more more items from the Library. · Cancel · Continue · How would you like to proceed? · This option simply removes the song from MixMeister's library. The music file remains on your hard disk. · This option will remove the song from MixMeister's library and delete the music file from your hard disk.
**Actions:** doCancelButtonProc, doContinueButtonProc
**Outlets:** o_panelObject, o_radioButtons

## EditTagDlg.nib
**Windows:** Edit Tag
**Custom classes:** EditTagController, MmMainWindow
**Menus:** minor | ## OtherViews | major | ## OtherViews | none | 1A | 2A | C | ## OtherViews | none | C#
**Texts:** Auto Detect · File Name · Beats Per Minute (BPM) · Number of Beats in Music File · Radio · Composer: · Album: · Rating: · Artist: · Genre: · Comments: · Title: · Year: · Label: · User 1: · User 2: · Box · Tap · 1/2x · 2x · Key: · Key Code: · Date Added: · Bitrate: · Tweaks: · System Font Text · Time: · Track Number: · OK · Cancel · Preview · Stop · Fast Forward
**Actions:** autoDetect:, beatOrBpm:, bpmEdit:, cancel:, doubleBpm:, fastForward:, halfBpm:, keyChange:, keyCodeChange:, keyTypeChange:, ok:, preview:, stop:, takeIntValueFrom:, tap:
**Outlets:** _album, _artist, _autoDetect, _beatStepper, _beats, _bitrate, _bpm, _bpmOrBeats, _comments, _composer, _dateAdded, _doubleBpm, _fileName, _genre, _halfBpm, _key, _keyCode, _keyType, _label, _rating, _tap, _time, _title, _trackNumber, _tweaks, _user1, _user2, _year, initialFirstResponder, nextKeyView, o_editTagController, o_editTagDlg

## FileOrDeviceDlg.nib
**Windows:** Panel
**Custom classes:** PlaylistController
**Texts:** Export my playlist to one or more files · Export my playlist to iTunes · Radio · What would you like to do? · Cancel · Continue
**Actions:** doCancelButton:, doOkButton:, doOptionsRadioButton:
**Outlets:** o_FileOrDeviceDlg

## FindFileErrorDlg.nib
**Windows:** Unable to Find File
**Custom classes:** FindFileErrorController, MmMainWindow
**Texts:** Skip this file · Specify a new location for the file · Radio · Do this again next time · filename · Cancel · OK · MixMeister cannot locate the following music file: · This file may have been moved or deleted.  If the file is located on a network, it may not be currently available. · What would you like to do?
**Actions:** cancel:, ok:
**Outlets:** o_doThisAgain, o_fileName, o_findFileErrorController, o_findFileErrorDlg, o_whatToDo

## ImportITunesDlg.nib
**Windows:** Import from iTunes
**Custom classes:** MmMainWindow
**Menus:** ## OtherViews
**Texts:** Cancel · MixMeister can import all or some of the music from your iTunes database. · Import all iTunes music · Import songs from an iTunes playlist · Radio · Import · Create categories for iTunes playlists
**Actions:** cancel:, matrixChanged:, ok:
**Outlets:** createCategoriesButton, o_importITunesDlg, playlistsButton, radioMatrix

## MainMenu.nib/keyedobjects-101300.nib
**Actions:** addBassMarker:, addEffectsParameterMarker:, addFilesToLibrary:, addLabelMarker:, addLoopEndMarker:, addLoopStartMarker:, addMeasureStartMarker:, addMidrangeMarker:, addToCategory:, addToEndOfPlaylist:, addTrebleMarker:, addVolumeMarker:, adjustTrackSettings:, appendPlayList:, arrangeInFront:, burnCD:, catPreviewPlay:, catPreviewStop:, cleanUpLibrary:, clearRecentFiles:, copy:, cut:, del:, delete:, deleteAllMeasureMarkers:, deleteBassMarkers:, deleteCategory:, deleteEffectsMarkers:, deleteFromLibrary:, deleteMidrangeMarkers:, deleteRulerMarkerItem:, deleteTrebleMarkers:, deleteVolumeMarkers:, doAudioSetupDialog:, dragTempo:, editRulerMarkerItem:, editTag:, exportLibrary:, exportPlaylistAsMobileMix:, exportPlaylistToDevice:, exportPlaylistToFile:, findSimilarItems:, findSimilarTracks:, handleMenuItem:, help:, helpBuyNow:, helpCheckForUpdates:, helpRegisterOnline:, helpSupport:, hide:, hideOtherApplications:, importITunes:, importLibrary:, jogBackward:, jogForward:, markerDelete:, markerEdit:, mixNow:, mixPerformanceNow:, newCategory:, newPlayList:, nextTrack:, openPlayList:, orderFrontStandardAboutPanel:, paste:, performMiniaturize:, performPause:, performZoom:, playPause:, preferences:, previousTrack:, printLibrary:, printPlaylist:, pushTempo:, quickSaveTweak:, redo:, removeFromActiveCategory:, resetPerformancePosition:, reverse:, rulerAddOriginalTempoMarker:, rulerAddTempoMarker:, savePlayList:, savePlayListAs:, searchTextDidChange:, selectAll:, setAsNextPerformanceTrack:, showPerformedTracks:, smartPlaylist:, snapTo1Measure:, snapTo2Measures:, snapTo4Measures:, snapTo8Measures:, snapToBeat:, snapToEighthNote:, snapToHalfNote:, snapToQuarterNote:, snapToSixteenthNote:, splitSegmentAtCursor:, stop:, stopAndCueNext:, terminate:, timelineRulerMeasuresAndBeats:, timelineRulerTime:, toggleAlbum:, toggleArtist:, toggleBitRate:, toggleBpm:, toggleComments:, toggleComposer:, toggleDateAdded:, toggleFileName:, toggleGenre:, toggleIndex:, toggleKey:, toggleKeyCode:, toggleLabel:, togglePlaylist:, toggleRating:, toggleTime:, toggleTitle:, toggleTrack:, toggleTransition:, toggleTweaked:, toggleUser1:, toggleUser2:, toggleYear:, trackPresets:, tweaks:, undo:, unhideAllApplications:, view2Strips:, view4Strips:, view6Strips:, view8Strips:, viewEffects:, viewEffectsRack:, viewLibrary:, viewSongSlicer:, zoomIn:, zoomOut:
**Outlets:** 

## MainMenu.nib/keyedobjects-110000.nib
**Actions:** addBassMarker:, addEffectsParameterMarker:, addFilesToLibrary:, addLabelMarker:, addLoopEndMarker:, addLoopStartMarker:, addMeasureStartMarker:, addMidrangeMarker:, addToCategory:, addToEndOfPlaylist:, addTrebleMarker:, addVolumeMarker:, adjustTrackSettings:, appendPlayList:, arrangeInFront:, burnCD:, catPreviewPlay:, catPreviewStop:, cleanUpLibrary:, clearRecentFiles:, copy:, cut:, del:, delete:, deleteAllMeasureMarkers:, deleteBassMarkers:, deleteCategory:, deleteEffectsMarkers:, deleteFromLibrary:, deleteMidrangeMarkers:, deleteRulerMarkerItem:, deleteTrebleMarkers:, deleteVolumeMarkers:, doAudioSetupDialog:, dragTempo:, editRulerMarkerItem:, editTag:, exportLibrary:, exportPlaylistAsMobileMix:, exportPlaylistToDevice:, exportPlaylistToFile:, findSimilarItems:, findSimilarTracks:, handleMenuItem:, help:, helpBuyNow:, helpCheckForUpdates:, helpRegisterOnline:, helpSupport:, hide:, hideOtherApplications:, importITunes:, importLibrary:, jogBackward:, jogForward:, markerDelete:, markerEdit:, mixNow:, mixPerformanceNow:, newCategory:, newPlayList:, nextTrack:, openPlayList:, orderFrontStandardAboutPanel:, paste:, performMiniaturize:, performPause:, performZoom:, playPause:, preferences:, previousTrack:, printLibrary:, printPlaylist:, pushTempo:, quickSaveTweak:, redo:, removeFromActiveCategory:, resetPerformancePosition:, reverse:, rulerAddOriginalTempoMarker:, rulerAddTempoMarker:, savePlayList:, savePlayListAs:, searchTextDidChange:, selectAll:, setAsNextPerformanceTrack:, showPerformedTracks:, smartPlaylist:, snapTo1Measure:, snapTo2Measures:, snapTo4Measures:, snapTo8Measures:, snapToBeat:, snapToEighthNote:, snapToHalfNote:, snapToQuarterNote:, snapToSixteenthNote:, splitSegmentAtCursor:, stop:, stopAndCueNext:, terminate:, timelineRulerMeasuresAndBeats:, timelineRulerTime:, toggleAlbum:, toggleArtist:, toggleBitRate:, toggleBpm:, toggleComments:, toggleComposer:, toggleDateAdded:, toggleFileName:, toggleGenre:, toggleIndex:, toggleKey:, toggleKeyCode:, toggleLabel:, togglePlaylist:, toggleRating:, toggleTime:, toggleTitle:, toggleTrack:, toggleTransition:, toggleTweaked:, toggleUser1:, toggleUser2:, toggleYear:, trackPresets:, tweaks:, undo:, unhideAllApplications:, view2Strips:, view4Strips:, view6Strips:, view8Strips:, viewEffects:, viewEffectsRack:, viewLibrary:, viewSongSlicer:, zoomIn:, zoomOut:
**Outlets:** 

## MainMenu.nib/keyedobjects.nib
**Windows:** MixMeister · Window
**Custom classes:** CatalogDataSource, CategoryComboDataSource, IdBstrItemFormatter, LibraryController, MmCornerView, MmEffectsList, MmEffectsListController, MmEffectsRackView, MmEfxCtrl, MmLibrary, MmMainDelegate, MmPlaylist, MmSongSlicer, MmSplitView, MmSplitViewDelegate, MmSplitViewDelegateNoCollapse, MmSplitViewDelegateNoCollapseHorz, MmTableView, MmTimeline, MmTimelineCtrlView, MmToolbar, MmTrackCtrlView, OutputConfigurationDlg, PlaylistController, PlaylistDataSource, TimelineController
**Menus:** Item1 | ## OtherViews | Item2 | Item3 | ## File | Add Files To Library... | New Playlist [n] | Open Playlist... [o] | Append Playlist... | Open Recent Playlist | ## Open Recent Playlist | Clear Menu | Save Playlist [s] | Save Playlist As… [S] | Export Playlist to File... | Export Playlist to iTunes... | Export Playlist as Mobile Mix... | Burn CD... | Print Library… | Print Playlist… [p] | ## View | Library | Effects | Song Slicer | Effects Rack | Zoom In [+] | Zoom Out [-] | Timeline Ruler | ## Timeline Ruler | Time | Measures and Beats | 2 Strips | 4 Strips | 6 Strips | 8 Strips | Show Performed Tracks [R] | ## Help | MixMeister Fusion Help [?] | Buy Now... | Register Online... | Check For Updates... | Support... | ## Menu | Cut [x] | Copy [c] | Paste [v] | Delete | Add To Category... [g] | Find Similar Tracks [f] | Set As Next Performance Track [n] | Tweaks... [w] | Quick Save Tweak [s] | Edit Tag... [e] | Adjust Track Settings... [t] | ## Columns | TITLE | ARTIST | BPM | ALBUM | TIME | KEY | KEYCODE | TWEAKED | YEAR | GENRE | COMPOSER | FILENAME | DATE ADDED | RATING | COMMENTS | TRACK | BITRATE | LABEL | USER 1 | USER 2 | PLAYLIST | ## Transitions | Item | ## Menu | TITLE | ARTIST | BPM | ALBUM | TIME | KEY | KEYCODE | TWEAKED | YEAR | GENRE | COMPOSER | FILENAME | DATE ADDED | RATING | COMMENTS | TRACK | BITRATE | LABEL | USER 1 | USER 2 | PLAYLIST | ## Menu | # | TITLE | ARTIST | BPM | KEY | KEYCODE | TRANSITION | ALBUM | TIME | YEAR | GENRE | COMPOSER | FILENAME | DATE ADDED | RATING | COMMENTS | TRACK | BITRATE | LABEL | USER 1 | USER 2 | Cut [x] | Copy [c] | Paste [v] | Delete | Add Volume Marker [v] | Add Treble Marker [t] | Add Midrange Marker [m] | Add Bass Marker [b] | Add Label Marker [l] | Add Effects Parameter Marker [e] | Add Loop Start Marker [9] | Add Loop End Marker [0] | Split Segment at Cursor [s] | Reverse | Tweaks... [w] | Adjust Track Settings... [t] | Edit | Delete | ## Menu | Cut [x] | Copy [c] | Paste [v] | Reverse | Delete Volume Markers | Delete Treble Markers | Delete Midrange Markers | Delete Bass Markers | Delete Effects Markers | Add Tempo Marker | Add Original Tempo Marker | Edit | Delete | 2 Strips | 4 Strips | 6 Strips | 8 Strips | ## Menu | Add to End of Playlist [q] | Delete from Library | Preview Song [] | Stop Previewing | Add to Category... [g] | Remove from Active Category | Find Similar Tracks [f] | Tweaks... [w] | Edit Tag... [e] | ## Menu | NSSearchFieldRecentsMenuItemTag | No Recent Searches |   | Clear | ## Menu | Add Measure Start Marker | Delete All Measure Markers | Bring All to Front | ## Window | Minimize [m] | About MixMeister | ## MixMeister | Preferences… [,] | Hide MixMeister [h] | Quit MixMeister [q] | Hide Others [h] | Show All | Copy [c] | ## Edit | Undo [z] | Cut [x] | Delete | Paste [v] | Select All [a] | Redo [Z] | Zoom | New Category... | ## Library | Delete Category... | Clean Up Library... | Import Library... | Export Library... | Play/Pause | ## Playback | Stop | Jog Forward | Jog Backward | Mix Now [] | Previous Track | Next Track | Reset Performance Position [r] | Drag Tempo [[] | Mix Performance Now [] | Fade and Cue Next [] | Push Tempo []] | Perform/Pause [] | Snap To Beat [B] | ## Tools | Audio Output Configuration... | 8 Measures | ## Snap To | Add To Category... [g] | Remove From Active Category... | Find Similar Tracks [f] | Add Bass Marker [b] | Add Volume Marker [v] | Add Treble Marker [t] | Add Midrange Marker [m] | Add Label Marker [l] | Add Effects Parameter Marker [e] | Add Loop Start Marker [9] | Add Loop End Marker [0] | Split Segment at Cursor [s] | Reverse | Set As Next Performance Track [n] | 4 Measures | Sixteenth Note | 2 Measures | Eighth Note | 1 Measure | Half Note | Quarter Note | Quick Save Tweak [s] | Tweaks... [w] | Edit Tag... [e] | Adjust Track Settings... [t] | Import from iTunes... | Smart Playlist... | ## MainMenu | MixMeister | Services | ## Services | File | Edit | View | Library | Columns | Playback | Tools | Transitions | Snap To | Window | Help
**Texts:** # · TITLE · ARTIST · BPM · KEY · KEYCODE · TRANSITION · ALBUM · TIME · YEAR · GENRE · COMPOSER · FILENAME · DATE ADDED · RATING · COMMENTS · TRACK · BITRATE · LABEL · USER 1 · USER 2 · Copy music files to the same folder · Item1 · File Format: · TWEAKED · PLAYLIST · Effect · SEARCH LIBRARY · search · 7.1.2 · Version
**Actions:** addBassMarker:, addEffectsParameterMarker:, addFilesToLibrary:, addLabelMarker:, addLoopEndMarker:, addLoopStartMarker:, addMeasureStartMarker:, addMidrangeMarker:, addToCategory:, addToEndOfPlaylist:, addTrebleMarker:, addVolumeMarker:, adjustTrackSettings:, appendPlayList:, arrangeInFront:, burnCD:, catPreviewPlay:, catPreviewStop:, cleanUpLibrary:, clearRecentFiles:, copy:, cut:, del:, delete:, deleteAllMeasureMarkers:, deleteBassMarkers:, deleteCategory:, deleteEffectsMarkers:, deleteFromLibrary:, deleteMidrangeMarkers:, deleteRulerMarkerItem:, deleteTrebleMarkers:, deleteVolumeMarkers:, doAudioSetupDialog:, dragTempo:, editRulerMarkerItem:, editTag:, exportLibrary:, exportPlaylistAsMobileMix:, exportPlaylistToDevice:, exportPlaylistToFile:, findSimilarItems:, findSimilarTracks:, handleMenuItem:, help:, helpBuyNow:, helpCheckForUpdates:, helpRegisterOnline:, helpSupport:, hide:, hideOtherApplications:, importITunes:, importLibrary:, jogBackward:, jogForward:, markerDelete:, markerEdit:, mixNow:, mixPerformanceNow:, newCategory:, newPlayList:, nextTrack:, openPlayList:, orderFrontStandardAboutPanel:, paste:, performMiniaturize:, performPause:, performZoom:, playPause:, preferences:, previousTrack:, printLibrary:, printPlaylist:, pushTempo:, quickSaveTweak:, redo:, removeFromActiveCategory:, resetPerformancePosition:, reverse:, rulerAddOriginalTempoMarker:, rulerAddTempoMarker:, savePlayList:, savePlayListAs:, searchTextDidChange:, selectAll:, setAsNextPerformanceTrack:, showPerformedTracks:, smartPlaylist:, snapTo1Measure:, snapTo2Measures:, snapTo4Measures:, snapTo8Measures:, snapToBeat:, snapToEighthNote:, snapToHalfNote:, snapToQuarterNote:, snapToSixteenthNote:, splitSegmentAtCursor:, stop:, stopAndCueNext:, terminate:, timelineRulerMeasuresAndBeats:, timelineRulerTime:, toggleAlbum:, toggleArtist:, toggleBitRate:, toggleBpm:, toggleComments:, toggleComposer:, toggleDateAdded:, toggleFileName:, toggleGenre:, toggleIndex:, toggleKey:, toggleKeyCode:, toggleLabel:, togglePlaylist:, toggleRating:, toggleTime:, toggleTitle:, toggleTrack:, toggleTransition:, toggleTweaked:, toggleUser1:, toggleUser2:, toggleYear:, trackPresets:, tweaks:, undo:, unhideAllApplications:, view2Strips:, view4Strips:, view6Strips:, view8Strips:, viewEffects:, viewEffectsRack:, viewLibrary:, viewSongSlicer:, zoomIn:, zoomOut:
**Outlets:** cornerView, dataSource, delegate, initialFirstResponder, m_playlistController, menu, o_ControlsView, o_CopyAuidoCheckBox, o_FormatPopup, o_FormatView, o_catalogTableView, o_categoryDataSource, o_columnMenu, o_contextMenuForKeyboard, o_effectsList, o_effectsListController, o_effectsListView, o_effectsRackView, o_fileMenu, o_libEffectsTab, o_libraryController, o_libraryView, o_mainWindow, o_minimizeToolbar, o_overlayToolBar, o_paneSelectToolbar, o_playListView, o_playlistController, o_playlistTableView, o_rackSlicerTab, o_recentFilesMenu, o_scrollView, o_searchField, o_songSlicer, o_songSlicerView, o_splashImage, o_splashScreen, o_splashVersionText, o_tableView, o_tbEfxMod, o_tbMinimize, o_timeline, o_timelineContextMenu, o_timelineController, o_timelineCtrlView, o_timelineMarkerContextMenu, o_timelineRangeContextMenu, o_timelineRulerContextMenu, o_timelineRulerMarkerContextMenu, o_timelineStripsContextMenu, o_toolBar, o_toolbar00, o_toolbar01, o_toolbar10, o_toolbar11, o_trackCtrlView, o_vertSplitView, o_viewMenu, searchMenuTemplate

## MusicFileNoAccessDlg.nib
**Windows:** Unable to modify files
**Custom classes:** MmMainDelegate, MusicFileNoAccessController
**Texts:** Don't try to update these files again. · Retry · OK · MixMeister is unable to update the following music files: · These files may be inaccessible because they are open in another application or they may be set to read-only.
**Actions:** ok:, retry:
**Outlets:** dataSource, o_dontTryAgain, o_fileList, o_musicFilesNoAccessController, o_musicFilesNoAccessDlg

## OutputConfigurationDlg.nib
**Windows:** Audio Output Configuration
**Custom classes:** OutputConfigurationDlg
**Menus:** Item1 | ## OtherViews | Item2 | Item3 | Item1 | ## OtherViews | Item2 | Item3 | Item1 | ## OtherViews | Item2 | Item3
**Texts:** Reliable Playback · Responsive Playback · Output Delay · CoreAudio · ASIO · Radio · Output Interface · Cancel · OK · Single Output: · Dual Output: · Output Mode · Main and Previw output: · Main output (speakers) · Preview output (headphones) · Advanced Settings
**Actions:** doCancelButton:, doDelaySlider:, doDisclosureToggle:, doDualMainPopup:, doDualPreviewPopup:, doInterfaceRadio:, doModeRadio:, doOkButton:, doSinglePopup:
**Outlets:** audioSetupPanel, oDelaySlider, oDualMainPopup, oDualPreviewPopup, oInterfaceRadio, oModeRadio, oSinglePopup, o_AdvancedDisclosureButton, o_AdvancedView, o_StandardView

## Preferences.nib
**Windows:** MixMeister Preferences · MIDI Configuration
**Custom classes:** IdBstrItemFormatter, MIDIConfigurationController, MmMainWindow, PrefLibraryController, PrefMidiController, PrefMusicFilesController, PrefPlaylistController, PrefPlotFilesController, PreferencesController
**Menus:** ## OtherViews | ## OtherViews | ## OtherViews
**Texts:** Hardware Control: · Control Template: · Customize · Midi Clock Output: · Update music files on my hard drive with Library settings · Keep the file on my hard drive (Just delete it from the Library) · Delete the file from my hard drive · Ask me what to do · Radio · When deleting music files from the Library: · Automatically update the library based on the following directories: · Add Directory... · Remove · Automatically Build Categories Based on Directory Structure · Text Cell · After creating a plot file for each song, MixMeister stores the plot file for later use.  This saves time when you load a track.  You can change the directory where the plot files are stored. · Plot File Directory: · Browse · Store plot files with music files · Restore Defaults · When adding tracks to the playlist, use this transition: · Automatic (play tracks at their original tempo) · Manual (play a group of beat mixed tracks at the same tempo by default) · Tempo control for beat mixed tracks... · OK · Cancel · Apply · Learn
**Actions:** addDirectory:, apply:, autoBuildCategories:, autoUpdateLibrary:, browse:, cancel:, customize:, directorySelected:, learn:, ok:, removeDirectory:, restoreDefaults:, selectControlTemplate:, selectHardwareControl:, selectMidiClockOutput:, selectionChanged:, somethingChanged:, storePlotFilesWithMusic:
**Outlets:** dataSource, formatter, o_apply, o_autoBuildCategories, o_autoUpdateLibrary, o_browse, o_controlTemplate, o_deletingMusicFiles, o_directories, o_hardwareControl, o_learn, o_midiClockOutput, o_midiCustomizeDlg, o_plotFileDirectory, o_prefLibraryController, o_prefMidiController, o_prefMusicFilesController, o_prefPlaylistController, o_prefPlotFilesController, o_preferencesController, o_preferencesDlg, o_removeDirectory, o_storePlotFilesWithMusic, o_tableView, o_tempoControl, o_transition, o_updateMusicFiles

## ProgressStatus.nib
**Windows:** Status
**Custom classes:** MmMainWindow, ProgressController
**Texts:** Cancel
**Actions:** cancel:
**Outlets:** actionText, o_progressController, o_progressDlg, progressIndicator

## RegistrationDlg.nib
**Windows:** MixMeister Product Registration
**Custom classes:** MmMainWindow, RegistrationController
**Texts:** MixMeister Product Registration · Welcome to MixMeister. · Please enter your license key: · OK · Cancel
**Actions:** cancel, ok
**Outlets:** o_registrationDlg, o_registrationKey

## SavePlaylistAudio.nib
**Custom classes:** SavePlaylistAudioController
**Menus:** Item1 | ## OtherViews | Item2 | Item3 | Item1 | ## OtherViews | Item2 | Item3
**Texts:** Save as type: · Format: · Estimated Disk Space Required: · Each song · Each track using label markers · Radio · Create separate files for:
**Actions:** changeFileType:, changeFormatPopup:, toggleSplitCheckBox:
**Outlets:** o_AccessoryView, o_DataFormat, o_FileType, o_SizeTextField, o_SplitCheckBox, o_SplitRadioButton

## SaveToDevice.nib
**Windows:** Save Playlist to Device
**Custom classes:** SaveToDeviceController
**Texts:** Name your mix for iTunes: · Artist: · Title: · Cancel · Save
**Actions:** doCancelButton, doSaveButton
**Outlets:** o_artistText, o_dialogPanel, o_saveButton, o_titleText

## SmartPlaylist.nib
**Windows:** Create Smart Playlist
**Custom classes:** CategoryComboDataSource, IdBstrItemFormatter, MmMainWindow
**Texts:** 25 · 100 · 140 · is · to · Select from category · Within BPM range · Where · Limit to · tracks · Cancel · Create · Automatically create a Playlist from the Library which contains the following tracks:
**Actions:** cancel:, ok:, takeIntValueFrom:, takeIntegerValueFrom:
**Outlets:** bpmHighTextField, bpmLowTextField, bpmRangeCheckBox, categoryCheckBox, categoryComboBox, dataSource, formatter, limitCheckBox, limitTextField, o_smartPlaylistDlg, whereCheckBox, whereComboBox, whereTextField

## StudioOutputConfigurationDlg.nib
**Windows:** Audio Output Configuration
**Custom classes:** OutputConfigurationDlg
**Menus:** Item1 | ## OtherViews | Item2 | Item3
**Texts:** Cancel · CoreAudio · ASIO · Radio · OK · Reliable Playback · Responsive Playback · Output Delay · Output Interface · Main output: · Output Mode · Advanced Settings
**Actions:** doCancelButton, doDelaySlider, doDisclosureToggle, doInterfaceRadio, doOkButton, doSinglePopup
**Outlets:** audioSetupPanel, oDelaySlider, oInterfaceRadio, oSinglePopup, o_AdvancedDisclosureButton, o_AdvancedView, o_StandardView

## TrackSettings.nib
**Windows:** Track Settings
**Custom classes:** AdjustTrackSettingsController, MmMainWindow
**Texts:** Primary Track · Overlay Track · Radio · OK · Cancel · System Font Text · Automatic · Beat Slicer · Beat sync with Master Tempo (Overlays only) · Track Style · semitones · Key Adjustment: · Blend Beats Using: · Slice Size:
**Actions:** blendChanged:, cancel:, keyStep:, keyTextChanged:, ok:, styleChanged:
**Outlets:** initialFirstResponder, o_adjustTrackSettingsController, o_adjustTrackSettingsDlg, o_beatSync, o_blendBeatsUsing, o_keyAdjustment, o_semitoneStepper, o_sliceSize, o_title, o_trackStyle

## TweaksDlg.nib
**Windows:** Tweaks · Save Tweak As...
**Custom classes:** MmMainWindow, TweaksController
**Texts:** System Font Text · OK · Cancel · (L)oad · (S)ave · Save (A)s... · (R)ename · (Del)ete · Set As (D)efault · Tweak Name:
**Actions:** cancel:, del:, load:, ok:, rename:, save:, saveAs:, saveAsCancel:, saveAsOK:, setAsDefault:
**Outlets:** initialFirstResponder, o_deleteButton, o_loadButton, o_renameButton, o_saveAsButton, o_saveAsName, o_saveAsPanel, o_saveButton, o_setAsDefaultButton, o_tableView, o_title, o_trackPresetsController, o_trackPresetsDlg

## UpdateFoundDlg.nib
**Windows:** MixMeister Product Updates
**Custom classes:** MmMainWindow, UpdateFoundController
**Texts:** Exit MixMeister and visit the download page · Get a reminder one week from now · Turn off the automatic check for updates · Radio · Cancel · OK · A new version of this software is available. · How would you like to proceed? · You can always check for updates manually by clicking "Check for Updates"in the help menu.
**Actions:** cancel, ok
**Outlets:** o_matrix, o_updateFoundController, o_updateFoundDlg

## WaitForAudioDevice.nib
**Windows:** Panel
**Custom classes:** WaitForAudioDevice
**Texts:** Please wait while your selected audio device(s) are initialized...
**Outlets:** o_panelObject

## WaitForITunesDlg.nib
**Windows:** Panel
**Custom classes:** iTunesController
**Texts:** Please wait while iTunes prepares the file...
**Outlets:** o_dialogPanel, o_progressBar

## WebView.nib
**Windows:** MixMeister
**Custom classes:** MmMainWindow
**Outlets:** o_webView

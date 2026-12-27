# JohnBeClippin

A portable audio replay recorder for Windows 11 x64. Save the last 1–300 seconds of PC audio with one shortcut, then mix the apps and microphone tracks you want for your Discord Soundboard.

[Download JohnBeClippin.exe](https://github.com/Kesslur/JohnBeClippin-Releases/releases/latest) · [All versions and source code](https://github.com/Kesslur/JohnBeClippin/releases)

## License

Copyright © 2026 Kesslur. JohnBeClippin is free software under the [GNU General Public License, version 3](LICENSE) (GPL-3.0-only). It comes without warranty. Open **Settings → GPLv3 license** in the app to read the license offline. The license covers the source and releases in this repository, including the original JohnClipper v1.0.0. Each [release](https://github.com/Kesslur/JohnBeClippin/releases) includes the corresponding source under its version tag. See [Build and verify](#build-and-verify) to build the app.

## Record your first clip

1. Run **JohnBeClippin.exe**. On first launch choose **Browse…** or keep the suggested Music folder, then click **Use this folder**. Recording and background startup begin after you confirm. Look for the green **Buffering** status. To opt out of automatic startup, open the gear and turn off **Start with Windows**.
2. Leave **Split by app** on beside **PC audio** to keep separate tracks. The **−** and **+** buttons and the up and down arrows in **Clip length** change it by five seconds. You can also type any whole number from 1 to 300. Enter **300** for a five-minute replay. Existing settings stay in place.
3. Press **Home** to save the previous 15 seconds with the defaults. To change the shortcut, click **Save hotkey** and press a key or combination. Esc cancels. Windows reserves F12 and some other shortcuts.
4. Open **Clips folder** or click the folder icon on a recent clip. Each timestamped folder has short MP3s for the audible sources and full-length WAVs in **Tracks**.
5. For a different moment, choose **Trim & export**. Check the tracks you want, then drag the highlight to move it or drag either edge to trim. Set **Length** up to 10 seconds, or click **Discord 4.9 s** for Soundboard. **Preview** and **Export** use the same tracks and time range. Export creates a new MP3 and selects it in Explorer.
6. In [Discord](https://discord.com/blog/how-to-use-the-discord-soundboard-add-more-sounds), open **Server Settings → Soundboard → Upload Sound** and select your MP3. Your account needs permission in that server.

![First launch showing the proposed folder and Browse button](docs/first-run.png)

The recorder and editor below show generated test audio. The mic starts off on a fresh install.

![JohnBeClippin showing two app channels and the push-to-talk setting](docs/home.png)

## Browse clips in the editor

Open **Trim & export** on a recording. **Next** opens the next older clip in the same order as Recent clips. **Previous** opens the next newer one. The timestamp beneath the editor title identifies the current recording. You can continue past the 40 clips shown on the home screen.

Switching clips stops playback and starts a fresh edit. Export any cut you want to keep before switching. Standalone imports and recordings outside your clips folder open without library navigation.

![Previous and Next beside All clips and the current timestamp beneath the editor title](docs/navigation.png)

## Widen the editor

Drag an edge or corner to resize the window. Double-click the title bar or use the square button beside Minimize to maximize or restore it. JohnBeClippin remembers the size and maximized state when you reopen it.

Wider waveforms reveal more detail and extra time labels. **Fine trim** expands too. Your zoom, selected tracks and cut stay in place, even during playback.

![The wide editor with four aligned waveforms and a shared trim selection](docs/wide.png)

## Listen to a clip

The number beside **Recent clips** counts every saved recording in your current clips folder. Only the newest 40 appear in the list. Hover over the number to see how many are shown. A recording with multiple tracks and exports counts once.

The play button beside a recent clip plays the full recording and shows progress below its name. Open **Trim & export** to listen to individual tracks.

- Click a checkbox or track name to include or mute it. **Solo** selects just that track. Changes leave the trim range in place. With no tracks checked, playback and export are disabled.
- **You · Mic** controls your voice independently. A recording with system and microphone audio starts with both checked. The saved **Full mix** stays on disk for quick playback.
- **PC audio** already includes your apps. Checking Discord or a game switches off PC audio to avoid doubling. Check as many apps as you want. Switching PC audio back on clears the individual apps. Your mic stays as you set it.
- **Play** starts the checked tracks at the beginning and continues to the end. You can adjust the selection as you listen.
- Point at a sound and **scroll up** to zoom in or **scroll down** to zoom out. All tracks stay aligned. A quarter-second view lets you place the trim handles precisely. Hold **Shift** and scroll to pan, or choose **Fit** to restore the full clip. You can also use **+** and **−** to zoom around the selection.
- For recordings over 30 seconds, **Fine trim** magnifies 12 seconds around the cut. You can zoom this waveform independently. Click a waveform to move there, then adjust the selection in the enlarged view.
- **Length** adjusts the highlighted section up to 10 seconds. Click **Discord 4.9 s** to set the cut to 4.9 seconds, or the whole clip if it’s shorter. You can still adjust the length afterward.
- An amber **Too long for Discord** warning appears above 4.9 seconds. It clears when you shorten the cut. You can still preview and export a longer MP3.
- On a fresh recording, the Discord preset keeps the last sound in the cut. It keeps the end of a selection that reaches the end of a recording. For other manual cuts and imports, it keeps your start point when there’s room.
- **Preview** plays exactly the highlighted section. Changing the selection stops that preview.
- The amber line and clock follow the audio across all tracks. The fine-trim view shows the same line while playback is inside its time range. Click **Stop** to end playback.

![Zooming and trimming a two-track clip](docs/zoom.png)

![The amber playhead follows a preview of You and Discord with PC audio and Game muted](docs/editor.png)

With a track focused, use **↑** or **↓** to focus another source, **Enter** to include or mute it, **←** or **→** to move by 0.1 seconds, **Shift** with those arrows to move by 0.01 seconds, and **Space** to preview or stop playback. **Esc** returns to the clip list.

## Cut out a piece

Drag the two white edges around the part you want to remove. Click **Cut out** or press **Delete**. The gap closes across all tracks, including muted ones, so the remaining audio stays in sync. A mint dashed line marks each join. For example, cutting out seconds 2–4 of a six-second clip leaves a four-second clip.

**Keep only** does the opposite and leaves just the highlighted part. Both buttons become available when you select less than the entire clip. **Undo** (Ctrl+Z) and **Redo** (Ctrl+Y or Ctrl+Shift+Z) remember up to 32 edits in the open editor.

![The two remaining pieces meet at the mint marker](docs/cut.png)

## Make one MP3 from several clips

1. Highlight the first part. For a simple end-to-end clip, use **Keep only** if you need to trim the first recording.
2. Click **Add audio**. Choose a recent recording, another part of the original, or **Open audio file…**.
3. Select tracks in the second recording, trim the highlight, and use **Preview**. **Cancel** or **Esc** returns to the first clip unchanged.
4. Choose where to put the second part.

| Action | Result |
| --- | --- |
| **Insert after** | Plays the new part after the original highlight. Later audio moves to make room. |
| **Replace** | Removes the original highlight and puts the new part in its place. |
| **Layer** | Starts the new part at the left edge of the original highlight. Both play together. |

![Selecting a sound effect to add](docs/add-audio.png)

Each addition gets a separate track. Use its slider, mute or Solo to balance it with the others. **Play** checks the whole timeline. **Preview** and **Export mix MP3** use the highlight, up to 10 seconds. Click **Discord 4.9 s** to make a shorter cut.

**Export before leaving the editor.** Edits and undo history are temporary. Your original files stay unchanged. Each added part can be up to 10 seconds, and the combined timeline can be up to 10 minutes.

![Two trimmed sources ready to export as one four-second MP3](docs/combined.png)

## Balance your microphone and Discord

In **Trim & export**, check **You · Mic** and **Discord**. Each active slider matches its waveform color. Use the slider below each track name to adjust it from −24 to +24 dB. For a loud mic and quiet call, try **−6 dB** on your mic and **+6 dB** on Discord. Click **Preview** and adjust as you listen. Click the dB value to reset only that track.

- **Solo** and mute keep each level until you leave the editor. Muted tracks stay out of the mix even if you move their sliders.
- **Master** controls the whole mix. **Auto** measures the highlighted audio after your track adjustments. **Reset** restores just the master level.
- Click **Export mix MP3** to save the balance you hear. Starting a new edit restores all levels to 0 dB. For a single track, use **Volume**.
- Separate sliders require separate tracks. If you only have a finished MP3, reopen the original clip folder or import separate files.

![Balancing Discord at +6 dB with You · Mic at −6 dB](docs/balance.png)

## Boost a quiet clip

Open **Trim & export**, check the tracks you want and highlight the cut. Click **Auto** to boost that mix toward a peak of −1 dB, up to +24 dB. A louder sound outside the highlight won't affect the measurement. Use **Preview** to listen and fine-tune **Master** (or **Volume** on a single track) from −24 to +24 dB. Start with your speakers low, especially when playing the entire recording.

**Play**, **Preview** and **Export** all use the same volume setting. You can move the slider while listening. A stereo limiter controls loud peaks when boosting. **Reset** returns to 0 dB. Each time you open the editor it starts at 0 dB. Export saves a new MP3 and leaves the originals untouched.

![A quiet Discord selection with a 12 dB boost in the editor](docs/volume.png)

## Open a clip to trim

Click **Open clip** beside Recent clips, press **Ctrl+O**, or drop an audio file anywhere on the recorder. The editor opens local WAV, MP3, M4A, AAC, FLAC and WMA files up to 10 minutes long using Windows media codecs.

- Select or drop multiple files to mix synchronized speakers, a stream or other separately recorded sources. The editor names each track after its file and aligns their starts at zero. Shorter tracks have silence at the end. Choose up to 16 files and 10 minutes of audio in total. Individual recordings need the same starting point.
- Click the waveform to center the selection, or drag the highlight to move it across all tracks. The highlight follows the latest mouse position each frame and lands where you release it. Drag either end to trim, or use the length slider to set the duration. The arrow buttons shift the selection by 0.1 seconds. For files over 30 seconds, **Fine trim** magnifies a 12-second window around the selection.
- Use **Preview** to check the cut, then **Export MP3**. The editor selects the new MP3 in Explorer. Exports from standalone files go in **Clips folder → Exports**, leaving your source unchanged. The editor releases its decoded audio when you leave.
- To reopen a multitrack recording, drop its entire clip folder or open an original WAV in its **Tracks** folder. The editor restores the other channels. Exports from a recording stay in that recording's folder.

![Fine trimming an imported audio file in the Soundboard editor](docs/detail.png)

## Change the clip saved sound

Open **Settings → Clip saved sound** to select **Prism**, **Arcade**, **Shutter**, **Pulse**, **Marimba** or **Off**. The new presets are louder. Start at a low volume and click **Preview** to listen. Upgrades keep the volume setting and map Chime to Prism, Pop to Arcade, and Click to Shutter. Select **Custom…** to use up to the first three seconds of a local audio file. Keep that file in place so the sound is available after restarting. If it cannot be loaded, the app uses Prism.

The confirmation plays after a recording is saved, including when you use the hotkey in the tray. A failed save stays silent. Repeated saves restart the sound, and a manual MP3 export does not play it. In the tray, the icon tooltip shows the most recent save time in place of the normal Windows success balloon.

## Delete a clip

In the editor, click **Delete** beside **Show files**. From Recent clips, use the red trash can beside **Trim & export**. Check the timestamp and file counts, then select **Delete clip** to move the entire recording to the Recycle Bin.

Deleting in the editor opens the next older recording automatically. If you delete the oldest clip, the editor opens the nearest newer one. Deleting the last clip returns you to **All clips**. Deleting from the list keeps you on the list.

Opening the confirmation stops playback. **Cancel** or **Esc** keeps your selection, track choices and volume levels. The editor offers deletion only for recordings in the active clips folder. Standalone imports and recordings opened from other folders stay protected.

![Delete confirmation in the editor showing five WAV tracks and five MP3s](docs/editor-delete.png)

The entire clip folder goes to the Windows Recycle Bin, including any trimmed exports stored there. Copies elsewhere are unaffected. To recover a clip, restore its folder from the Recycle Bin, then minimize and reopen JohnBeClippin from the tray. If the folder contains unexpected files, changes during confirmation, or cannot be recycled, the app stops the operation.

## Check for updates

By default, JohnBeClippin checks GitHub once for a newer stable version 30 seconds after launch. It stays quiet if you’re up to date or offline. At sign-in the app stays in the tray and sends a Windows notification if an update is available. Click the notification or open the app to see what changed.

Use **Settings → Check for updates** to check immediately. A manual check during those 30 seconds cancels the scheduled check. Both checks show **What’s new** with the version and a scrollable summary from that release. **Full notes on GitHub** opens the page for that exact version. If there are no notes, the prompt says so. Checking never starts a download on its own.

- **Update & restart** downloads the version shown. The app checks the file name, size, SHA-256 and version before installing. Save your replay first.
- **Later** dismisses the offer until your next launch. You can keep recording without interruption.
- Turn off **Settings → Check for updates at startup** to prevent automatic checks.

[Example prompt with simulated release notes](docs/update.png)

You can cancel during a manual check or download. When editing a clip, you’ll be asked before the restart discards your current edit.

Saved clips and preferences stay in place. Restarting clears the unsaved replay buffer. A versioned backup of the previous executable stays in the same folder. Use a writable folder. If the new process cannot start, the app tries to restore the previous version.

The in-app notes appear starting with v1.8.5. On v1.8.3 and v1.8.4, the manual check installs available updates immediately. Versions before v1.8.3 need one manual update. Exit the app and replace your copy with the [latest executable](https://github.com/Kesslur/JohnBeClippin/releases/latest/download/JohnBeClippin.exe).

## Startup and upgrades

The executable lists **Kesslur** as its company for Startup apps. This is file metadata. The portable release is unsigned, so Windows may still show an [unrecognized app warning](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation). To check a download, compare its SHA-256 with the hash in the release notes.

At Windows sign-in the app runs in the notification area without opening its window. Click its tray icon or run the executable again to open it. Right-click the tray icon to save, pause or exit. To move or uninstall the app, turn off **Start with Windows** before removing the executable. Run it from its new location to update the launch path if startup was left on.

The settings gear controls startup and your clips folder. Changes save immediately. The recorder also remembers your duration, shortcuts, app separation, microphone mode and device. **Pause** stays in effect after you restart, until you choose **Resume**.

When upgrading from JohnClipper, close the previous app first so it releases the save hotkey. The new version reads the previous preferences on first launch and keeps your existing clips folder. Existing users keep their save key and clips folder. Your previous push-to-talk key moves to **In-game**. A new install suggests **Music → JohnBeClippin**. Canceling setup exits without recording and asks again on your next launch.

![Startup, clips folder, save sound and update settings](docs/settings.png)

## Microphone and push to talk

**Off** releases the microphone. **Open mic** includes the selected input continuously. **Push to talk** keeps the device open and includes mic audio while either shortcut is held. Both shortcuts control the same microphone track. Holding both at once records the audio once. The recorder never sends keystrokes to Discord or your game.

For middle mouse, Mouse 4 (Back) and Mouse 5 (Forward), the recorder also uses Windows Raw Input. This lets it detect a held side button in the background when another app consumes the shortcut. It watches only the configured mouse buttons during push to talk, plus these three buttons while assigning a shortcut. It does not store pointer movements.

Hold a talk key and speak. **Mic live** means the input has a signal. After release, **Mic in replay** means the buffer contains mic audio. If you see **Waiting for key** while pressing the button, check the shortcut. For **Key held · no signal**, check the selected input and the mic’s mute switch. If a hold produced no sound, the app warns you when saving the other tracks. When the mic is enabled and no mic track is saved, the editor explains whether it detected a hold, received silence or found the input unavailable. A five-byte JohnBeClippin.mic file in that clip folder stores the reason without device names, key bindings or audio. A recording without a microphone WAV cannot supply a separate voice track later.

Use the switches beside **Discord** and **In-game** to enable either shortcut alone or both together. Turning a switch off keeps its key and Auto preference. Both switches remember their state after a restart. With both off, neither shortcut records your voice. Select **Off** in the microphone menu to release the device.

![Discord enabled with the saved in-game key switched off](docs/discord-only.png)

- **Discord** defaults to **Auto**. When push to talk is active, JohnBeClippin follows the default shortcut saved by the Discord Phoenix desktop client in **Voice & Video**. Give it a few seconds after changing the key. Discord’s Mouse 3 and Mouse 4 correspond to Windows Mouse 4 (Back) and Mouse 5 (Forward).
- **In-game** is optional. Click it and press your game's talk key. Change either slot with a key, key combination, middle click or side button. Press **Esc** to cancel or click **×** to clear a slot. Setting or clearing Discord manually turns off **Auto**. Click **Auto** to follow Discord again.
- Auto reads the local voice preference in `%APPDATA%\discord\phoenix\roaming_prefs.json` while recording in push-to-talk mode. It never modifies Discord. Other clients, voice-activity mode, unsupported combinations or format changes can leave the Discord slot unassigned. Use **Set key** in that case. Pick a different save hotkey if one overlaps a talk key.

## Controls and files

- Select **Windows default** to follow the default input, or choose a specific mic. An automatic Windows input change keeps your buffered mic audio. Manually changing the microphone mode or device clears the pending mic track. Turning off **Split by app** clears the pending isolated tracks. The PC mix remains available.
- Minimize to keep listening in the notification area. Click the tray icon to restore the window or right-click it for quick actions. **Pause** and **Exit** discard unsaved audio. The close button exits.
- Settings live in `%LOCALAPPDATA%\JohnBeClippin\Settings.xml`. The app requests public release information from GitHub at startup unless you disable startup checks. You can also check manually. The executable downloads only after you select **Update & restart**. It never uploads audio, clip names or settings, and never captures video.
- **PC audio** includes audio playing across Windows outputs. **Full mix** adds your microphone when both have sound. The PC mix is not summed with the app tracks. **App - …** and **Microphone** are the individual sources. Silent tracks are omitted. A save during startup includes only the audio available so far.
- WAV originals are 44.1 kHz stereo 16-bit PCM. Each automatic MP3 takes up to 4.9 seconds near the last sound in its track. This leaves space for MP3 padding under [Discord’s five-second and 512 KB limits](https://discord.com/blog/how-to-use-the-discord-soundboard-add-more-sounds). If automatic trimming misses what you wanted, the editor uses the full WAV.
- Audio stays in a rolling RAM buffer until you save. A continuously audible track uses about 2.7 MiB of sample storage at the default length, including a second of space for late packets. At five minutes, allow about 51 MiB of RAM per continuously active track and 50.5 MiB of disk space per full WAV. Saving processes the app tracks one at a time. Silent sections do not need new audio pages. Longer buffers and more active apps increase memory use. Encoding runs on save.

## Windows audio limits

- Windows [captures process trees](https://learn.microsoft.com/en-us/windows/win32/api/audioclientactivationparams/ns-audioclientactivationparams-audioclient_process_loopback_params). JohnBeClippin keeps independent Discord, PTB and Canary audio processes on separate tracks when Windows exposes them. **Discord** and **Discord (2)** identify separate outputs. A single output can contain multiple people and a watched stream. The recorder cannot separate them or identify speakers from that mix.
- For separate speaker recordings in a server voice channel, get everyone's permission and use a dedicated bot such as [Craig](https://craig.chat/get-started/). Download the aligned individual audio files, then select them together in **Open clip**. That recording happens separately from this app. [Discord does not allow bots to join group DMs](https://docs.discord.com/developers/topics/oauth2#bot-users).
- A new or very brief sound may begin before Windows reports its app. Check **PC audio** for the start of the sound, Windows notifications, and other audio without an identifiable app. Protected content and exclusive audio paths may be unavailable.
- If Windows cannot open the all-output stream, the app reports the fallback to the default playback device. In this mode playback and confirmation sounds can also be captured in later clips. Use headphones to avoid acoustic echo when using a microphone.
- If the mic cannot start, check the selected device and **Settings → Privacy & security → Microphone** in Windows. On Windows N, MP3 export may need the Media Feature Pack. WAVs are written first.

## Build and verify

Run these PowerShell commands from the project folder on Windows 11 x64 with .NET Framework 4.8 or newer. The build uses the Windows Framework C# compiler and WPF. It needs no package downloads. The executable, tray and windows share the artwork in [assets](assets). To regenerate the multi-resolution icon from the supplied SVG, run **.\assets\MakeIcon.ps1** in Windows PowerShell.

```powershell
.\build.ps1
.\build.ps1 -Test
.\build.ps1 -Stress
.\build.ps1 -PlaybackTest
.\build.ps1 -RecycleTest
.\build.ps1 -Hardware
```

**-Test** exercises update checks offline, including automatic and manual prompts, long and missing release notes, dismissal, consent, preference persistence, late responses, invalid releases, cancellation, damaged downloads and a restart between two disposable test executables. Run **.\build\ReleaseProbe.exe --live** after testing to download and verify the latest public build without installing it.

**-Test** checks 160 randomized edits, audio at joins, zoom, undo and redo, short replacements, muted tracks, and a decoded MP3 containing both test sources. The offscreen editor tests also check that the originals are byte-identical after editing.

**-Test** verifies the Windows company metadata and all nine embedded icon sizes. It also exercises replay timing, delayed microphone packets, Mouse 4 through WAV export, Discord process grouping, silence, dual mic shortcuts, synthetic Discord preference changes, stereo mixing, MP3 frames, first-run cancellation and confirmation, settings migration, UI rendering, slider positions and keyboard steps, dropdown selection, waveform detail and playhead alignment across window sizes, cursor-centered wheel zoom, panning, synchronized trimming, automatic boost on quiet and canceling tracks, measured MP3 gain after decoding, file decoding, imported crops and simulated confirmation sounds. To test a reduced-volume Prism sound on the current output, run **.\build\SoundProbe.exe --play** after **-Test**. Add **-Stage** to compile the executable into the build directory while an older version is running. **-Hardware** needs an interactive Windows session and a working output device. It plays quiet test tones, checks automatic app separation and exercises hidden tray startup and hotkey handling. Neither suite opens your microphone or registers itself for startup.

**-PlaybackTest** checks resizing on all edges and corners, maximize and restore, saved dimensions, tray startup and hotkey delivery with a hidden test window, then sends silent samples to the current Windows output to check position reporting, cancellation and playback boundaries. **-Test** checks that full playback and preview supply the exact expected samples and synchronize the editor playheads.

**-Stress** uses synthetic audio and temporary files for five-minute recording, playback and end trimming, buffer resizing, concurrent saves, rapid editor changes, total counts beyond 40 visible clips, navigation across 42 clips and automatic selection after deletion, waveform dragging with 2 and 12 tracks, unreadable tracks and simulated clip deletion. It also checks all 49 volume levels, independent stereo track balances, 16 boosted tracks at once, live gain changes, irregular playback reads, delayed and duplicate packets, randomized push-to-talk holds and slow exports while switching clips. **-RecycleTest** separately sends one tiny generated folder to the real Windows Recycle Bin. It needs an interactive desktop and a drive that supports recycling. It never empties the bin.

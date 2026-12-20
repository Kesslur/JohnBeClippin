# JohnClipper

A portable audio replay recorder for Windows 11 x64. Save the last 1–120 seconds of PC audio with one shortcut, then pick an isolated app, your microphone, or the mix for your Discord Soundboard.

[Download JohnClipper.exe from Releases](https://github.com/Kesslur/JohnClipper/releases/latest)

## Record your first clip

1. Run **JohnClipper.exe**. No installer or administrator account is needed. Look for the green **Buffering** status.
2. Leave **Split by app** on to keep separate tracks. Set **Clip length** to 1–120 seconds. You can type the number or use the minus and plus buttons.
3. Press **F8** to save the previous 15 seconds with the defaults. To change the shortcut, click **Save hotkey** and press a key or combination. Esc cancels. Windows reserves F12 and some other shortcuts.
4. Open **Clips folder** or click the folder icon on a recent clip. Each timestamped folder has short MP3s for the audible sources and full-length WAVs in **Tracks**.
5. For a different moment, choose **Trim & export**. Pick a track, drag the selection or either edge, and use **Preview**. **Export Soundboard MP3** creates a new file and selects it in Explorer.
6. In [Discord](https://discord.com/blog/how-to-use-the-discord-soundboard-add-more-sounds), open **Server Settings → Soundboard → Upload Sound** and select your MP3. Your account needs permission in that server.

The recorder and editor below show generated test audio. The mic starts off on a fresh install.

![JohnClipper showing two app channels and the push-to-talk setting](docs/home.png)

![Selecting the final few seconds of a saved recording](docs/editor.png)

## Controls and files

- **Off** releases the microphone. **Open mic** includes the selected input. **Push to talk** keeps the input device open but only adds samples captured while your hotkey is held. The default is **V**. Click **Hold V** to change it to another key, combination, middle mouse button or side button. The modes and device are remembered between launches.
- Select **Windows default** to follow the default input, or choose a specific mic. Changing microphone mode or device clears the pending mic track. Turning off **Split by app** clears the pending isolated tracks. The PC mix remains available.
- Minimize to keep listening in the notification area. Click the tray icon to restore the window or right-click it for quick actions. **Pause** and **Exit** discard unsaved audio. The close button exits.
- The default folder is **Music → JohnClipper**. The gear changes it. Settings live in `%LOCALAPPDATA%\JohnClipper\Settings.xml`. The app has no network or upload feature. It never captures video.
- **PC audio** includes audio playing across Windows outputs. **Full mix** adds your microphone when both have sound. The PC mix is not summed with the app tracks. **App - …** and **Microphone** are the individual sources. Silent tracks are omitted. A save during startup includes only the audio available so far.
- WAV originals are 44.1 kHz stereo 16-bit PCM. Each automatic MP3 takes up to 4.9 seconds near the last sound in its track. This leaves space for MP3 padding under [Discord’s five-second and 512 KB limits](https://discord.com/blog/how-to-use-the-discord-soundboard-add-more-sounds). If automatic trimming misses what you wanted, the editor uses the full WAV.
- Audio stays in a rolling RAM buffer until you save. A continuously audible track uses about 2.7 MiB of sample storage at the default length, including a second of space for late packets. Silent sections do not need new audio pages. Longer buffers and more active apps increase memory use. Encoding runs on save.

## Windows audio limits

- Windows [captures process trees](https://learn.microsoft.com/en-us/windows/win32/api/audioclientactivationparams/ns-audioclientactivationparams-audioclient_process_loopback_params). Audio that an app has already mixed, including different people in a Discord call or tabs in one browser, can share one track.
- A new or very brief sound may begin before Windows reports its app. Check **PC audio** for the start of the sound, Windows notifications, and other audio without an identifiable app. Protected content and exclusive audio paths may be unavailable.
- If Windows cannot open the all-output stream, the app reports the fallback to the default playback device. In this mode previews can also be captured. Use headphones to avoid acoustic echo when using a microphone.
- If the mic cannot start, check the selected device and **Settings → Privacy & security → Microphone** in Windows. On Windows N, MP3 export may need the Media Feature Pack. WAVs are written first.

## Build and verify

Run these PowerShell commands from the project folder on Windows 11 x64 with .NET Framework 4.8 or newer. The build uses the Windows Framework C# compiler and WPF. It needs no package downloads.

```powershell
.\build.ps1
.\build.ps1 -Test
.\build.ps1 -Hardware
```

**-Test** exercises replay timing, silence, mic gating with generated samples, stereo mixing, MP3 frames, UI rendering, trimming and file handling. **-Hardware** needs an interactive Windows session and a working output device. It plays quiet test tones, checks automatic app separation and exercises tray and hotkey handling. Neither suite opens your microphone.

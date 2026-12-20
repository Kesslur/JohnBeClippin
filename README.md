# JohnBeClippin

A portable audio replay recorder for Windows 11 x64. Save the last 1–120 seconds of PC audio with one shortcut, then pick an isolated app, your microphone, or the mix for your Discord Soundboard.

[Download JohnBeClippin.exe from Releases](https://github.com/Kesslur/JohnBeClippin/releases/latest)

## Record your first clip

1. Save **JohnBeClippin.exe** in the folder where you want to keep it, then run it. Look for the green **Buffering** status. The first launch enables background startup at sign-in for your Windows account. To opt out, open the gear and turn off **Start with Windows**.
2. Leave **Split by app** on to keep separate tracks. The **−** and **+** buttons and the up and down arrows in **Clip length** change it by five seconds. You can also type any whole number from 1 to 120.
3. Press **F8** to save the previous 15 seconds with the defaults. To change the shortcut, click **Save hotkey** and press a key or combination. Esc cancels. Windows reserves F12 and some other shortcuts.
4. Open **Clips folder** or click the folder icon on a recent clip. Each timestamped folder has short MP3s for the audible sources and full-length WAVs in **Tracks**.
5. For a different moment, choose **Trim & export**. Click a track name or waveform to select it. Drag the highlight to move it or drag either edge to trim. All waveforms share one time range, so switching tracks keeps your cut. **Preview** and **Export** use the selected track. Export creates a new MP3 and selects it in Explorer.
6. In [Discord](https://discord.com/blog/how-to-use-the-discord-soundboard-add-more-sounds), open **Server Settings → Soundboard → Upload Sound** and select your MP3. Your account needs permission in that server.

The recorder and editor below show generated test audio. The mic starts off on a fresh install.

![JohnBeClippin showing two app channels and the push-to-talk setting](docs/home.png)

![Selecting the Discord track from five synchronized waveforms](docs/editor.png)

With a track focused, use **↑** or **↓** to switch sources, **←** or **→** to move by 0.1 seconds, **Shift** with those arrows to move by 0.01 seconds, and **Space** to preview. **Esc** returns to the clip list.

## Delete a clip

Click the red trash can beside **Trim & export**. Check the timestamp and the numbers of WAV and MP3 files, then select **Delete clip**. **Cancel** or **Esc** leaves the clip untouched.

![A clip deletion confirmation showing five WAV tracks and five MP3s](docs/delete.png)

The entire clip folder goes to the Windows Recycle Bin, including any trimmed exports stored there. Copies elsewhere are unaffected. To recover a clip, restore its folder from the Recycle Bin, then minimize and reopen JohnBeClippin from the tray. If the folder contains unexpected files, changes during confirmation, or cannot be recycled, the app stops the operation.

## Startup and upgrades

At Windows sign-in the app runs in the notification area without opening its window. Click its tray icon or run the executable again to open it. Right-click the tray icon to save, pause or exit. To move or uninstall the app, turn off **Start with Windows** before removing the executable. Run it from its new location to update the launch path if startup was left on.

The settings gear controls startup and your clips folder. Changes save immediately. The recorder also remembers your duration, shortcuts, app separation, microphone mode and device. **Pause** stays in effect after you restart, until you choose **Resume**.

When upgrading from JohnClipper, close the previous app first so it releases the save hotkey. The new version reads the previous preferences on first launch and keeps your existing clips folder. A fresh install uses **Music → JohnBeClippin**. Your original clips and settings stay in place.

![Startup and folder preferences](docs/settings.png)

## Controls and files

- **Off** releases the microphone. **Open mic** includes the selected input. **Push to talk** keeps the input device open but only adds samples captured while your hotkey is held. The default is **V**. Click **Hold V** to change it to another key, combination, middle mouse button or side button. The modes and device are remembered between launches.
- Select **Windows default** to follow the default input, or choose a specific mic. Changing microphone mode or device clears the pending mic track. Turning off **Split by app** clears the pending isolated tracks. The PC mix remains available.
- Minimize to keep listening in the notification area. Click the tray icon to restore the window or right-click it for quick actions. **Pause** and **Exit** discard unsaved audio. The close button exits.
- Settings live in `%LOCALAPPDATA%\JohnBeClippin\Settings.xml`. The app has no network or upload feature. It never captures video.
- **PC audio** includes audio playing across Windows outputs. **Full mix** adds your microphone when both have sound. The PC mix is not summed with the app tracks. **App - …** and **Microphone** are the individual sources. Silent tracks are omitted. A save during startup includes only the audio available so far.
- WAV originals are 44.1 kHz stereo 16-bit PCM. Each automatic MP3 takes up to 4.9 seconds near the last sound in its track. This leaves space for MP3 padding under [Discord’s five-second and 512 KB limits](https://discord.com/blog/how-to-use-the-discord-soundboard-add-more-sounds). If automatic trimming misses what you wanted, the editor uses the full WAV.
- Audio stays in a rolling RAM buffer until you save. A continuously audible track uses about 2.7 MiB of sample storage at the default length, including a second of space for late packets. Silent sections do not need new audio pages. Longer buffers and more active apps increase memory use. Encoding runs on save.

## Windows audio limits

- Windows [captures process trees](https://learn.microsoft.com/en-us/windows/win32/api/audioclientactivationparams/ns-audioclientactivationparams-audioclient_process_loopback_params). Audio that an app has already mixed, including different people in a Discord call or tabs in one browser, can share one track.
- For separate speaker recordings in a server voice channel, get everyone's permission and use a dedicated bot such as [Craig](https://craig.chat/get-started/). That recording happens separately from this app. [Discord does not allow bots to join group DMs](https://docs.discord.com/developers/topics/oauth2#bot-users).
- A new or very brief sound may begin before Windows reports its app. Check **PC audio** for the start of the sound, Windows notifications, and other audio without an identifiable app. Protected content and exclusive audio paths may be unavailable.
- If Windows cannot open the all-output stream, the app reports the fallback to the default playback device. In this mode previews can also be captured. Use headphones to avoid acoustic echo when using a microphone.
- If the mic cannot start, check the selected device and **Settings → Privacy & security → Microphone** in Windows. On Windows N, MP3 export may need the Media Feature Pack. WAVs are written first.

## Build and verify

Run these PowerShell commands from the project folder on Windows 11 x64 with .NET Framework 4.8 or newer. The build uses the Windows Framework C# compiler and WPF. It needs no package downloads.

```powershell
.\build.ps1
.\build.ps1 -Test
.\build.ps1 -Stress
.\build.ps1 -RecycleTest
.\build.ps1 -Hardware
```

**-Test** exercises replay timing, silence, mic gating with generated samples, stereo mixing, MP3 frames, settings migration, UI rendering, synchronized trimming and file handling. **-Hardware** needs an interactive Windows session and a working output device. It plays quiet test tones, checks automatic app separation and exercises hidden tray startup and hotkey handling. Neither suite opens your microphone or registers itself for startup.

**-Stress** uses synthetic audio and temporary files for buffer resizing, concurrent saves, rapid editor changes, unreadable tracks and simulated clip deletion. **-RecycleTest** separately sends one tiny generated folder to the real Windows Recycle Bin. It needs an interactive desktop and a drive that supports recycling. It never empties the bin.

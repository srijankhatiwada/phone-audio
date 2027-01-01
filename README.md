# Phone Audio

**Your headphones are plugged into your PC. Your music is on your iPhone.**

Phone Audio connects the two.

It turns your Windows PC into a Bluetooth speaker for your iPhone, so the sound from your phone plays in the headphones you're already wearing.

No unplugging. No adapters. Nothing to install on the phone.

### [Download PhoneAudio.exe](https://github.com/srijankhatiwada/phone-audio/releases/latest/download/PhoneAudio.exe)

![Phone Audio showing a connected iPhone](docs/connected.png)

## Why it exists

You're at your desk with wired headphones on.

A video, a song or a voice note comes up on your iPhone.

Now you have to unplug, find an adapter, or take your headphones off.

With Phone Audio, you press play on the phone and hear it in the same headphones. Your PC's own sound keeps playing too.

## Set it up

You only pair once.

1. **Plug your headphones into the PC.**
2. **Open `PhoneAudio.exe`.** If Bluetooth is off, click **Turn on Bluetooth**.
3. **On the iPhone, open Settings > Bluetooth** and stay on that screen.
4. **In the app, click Pair a phone.** In the Windows settings that open, choose **Add device > Bluetooth** and pick your iPhone.
5. **Accept the code** on both the phone and the PC.

When the dot turns green, play something on your iPhone.

Next time, just open the app. It tries to connect by itself.

> **Windows shows a warning?** The app isn't code-signed, so SmartScreen may stop it the first time. If you're happy to run it, choose **More info > Run anyway**. You can also read the code and [build it yourself](#build-it-yourself).

## What you need

- A 64-bit PC with Windows 11, or Windows 10 version 2004 or later
- Bluetooth on the PC
- An iPhone

Other phones that play audio over Bluetooth should work too, but only an iPhone has been tested.

## Good to know

- **Keep the app open while you listen.** Minimize it and it hides in the system tray.
- **There is a short delay.** That's how Bluetooth audio works, and the app can't remove it. Music is fine. Fast games will feel out of sync.
- **It plays media, not phone calls.**
- **Wired headphones work best.** Bluetooth headphones can work too, but they add more delay and may stutter.

## Something not working?

| Problem | Try this |
|---|---|
| The iPhone isn't in the Windows list | Keep **Settings > Bluetooth** open on the iPhone while you search |
| The app says "Waiting for your phone" | Tap your PC's name in the iPhone's Bluetooth list, or click **Try again** |
| It's connected, but there's no sound | Check the volume on both devices, then click **Change** and choose your headphones |
| The sound stutters | Move the phone closer to the PC, and use 5 GHz Wi-Fi if you can |
| It worked before, but won't connect now | Remove the iPhone in Windows and the PC on the iPhone, then pair again |

Still stuck? [Open an issue](https://github.com/srijankhatiwada/phone-audio/issues) and describe what the app shows. `PhoneAudio.log`, next to the app, has the details. It includes your phone's name, so check it before you share it.

## Build it yourself

You don't need Visual Studio or an SDK. The script uses the C# compiler that comes with Windows.

```powershell
git clone https://github.com/srijankhatiwada/phone-audio.git
cd phone-audio
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This creates `PhoneAudio.exe` in the same folder.

## How it works

Windows can receive Bluetooth audio, but it has no button to turn that on. Phone Audio is that button.

It uses the Windows [`AudioPlaybackConnection`](https://learn.microsoft.com/uwp/api/windows.media.audio.audioplaybackconnection) API. Windows handles the audio and plays it through your default output. The app itself never records it or sends it anywhere.

All the code is in one file: [PhoneAudio.cs](PhoneAudio.cs).

## License

[MIT](LICENSE). Use it, change it and share it. Just keep the copyright and license notice.

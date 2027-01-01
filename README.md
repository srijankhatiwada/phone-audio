# Phone Audio

**Your headphones are plugged into your PC. Your music is on your iPhone.**

Phone Audio connects the two.

It turns your Windows PC into a Bluetooth speaker for your iPhone, so the sound from your phone plays in the headphones you're already wearing.

No unplugging. No adapters. Nothing to install on the phone.

It also works the other way: one button plays your PC's sound on your iPhone.

**New in 1.2:** [take iPhone calls on your PC](#take-iphone-calls-on-your-pc). This one needs extra setup.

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

## Play the PC on your iPhone

1. **Put the PC and the iPhone on the same Wi-Fi.**
2. **Click Play PC sound on iPhone.** The first time, choose **Allow**, then **Yes** when Windows asks. This lets devices on your own network reach this app.
3. **Scan the code** with the iPhone's camera and open the link.
4. **If Safari says the connection is not private,** tap **Show Details**, then **visit this website**. It appears because your PC makes its own certificate, and no company vouches for it. Do this first scan on a network you trust.
5. **Tap Play PC sound here.**

![The code on the PC, and the page on the iPhone](docs/play-on-iphone.png)

Click **Stop and go back** to hear the iPhone on your PC again.

- **This direction uses Wi-Fi and Safari,** because an iPhone can't be a Bluetooth speaker for a PC.
- **It plays one direction at a time.** Both at once would make an echo.
- **The PC keeps playing too,** so you hear it in both places.
- **Keep the page open and the screen on.** The iPhone may stop the sound when it locks.
- **There is a small delay.** Music is fine, but videos may look slightly out of sync.

> This part is new, and it works on a real iPhone. If something doesn't work on yours, please [open an issue](https://github.com/srijankhatiwada/phone-audio/issues).

## Take iPhone calls on your PC

Windows keeps calls separate from music, and only lets registered apps handle them. So this part is off until you set it up.

![The call window](docs/call.png)

### Set it up once

1. **Download [PhoneAudio-with-calls.zip](https://github.com/srijankhatiwada/phone-audio/releases/latest/download/PhoneAudio-with-calls.zip)** and unzip it somewhere permanent. Don't move the folder afterwards.
2. **Turn on Developer Mode.** Open Windows **Settings**, search for **Developer Mode** and turn it on.
3. **Close Phone Audio**, open PowerShell in the unzipped folder and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\calls\enable-calls.ps1
```

4. **Open `PhoneAudio.exe`** from that folder and click **Take iPhone calls on this PC**.

> **Developer Mode lowers a protection.** Windows will then let other apps be registered without the usual signature check. Keep it on only if you're comfortable with that. Microsoft's own [Phone Link](https://support.microsoft.com/help/4531605) can also take iPhone calls and doesn't need it.

### During a call

- The call's sound moves to the PC by itself. A small window lets you **answer, decline, mute, end** the call, or **move it back to the iPhone**.
- **To keep using the iPhone's microphone,** open Control Center on the iPhone during the call, tap the call controls, and choose **iPhone Microphone** next to **Audio Input**. This needs iOS 26 or later. Only the iPhone can change this, so the **Use iPhone mic** button shows you the steps.
- **Video stays on the iPhone.** Only the sound moves.

### What has been tested

Calls from a real iPhone have been taken on one Windows 11 PC. Choosing the iPhone's microphone, FaceTime, WhatsApp and other PCs haven't been confirmed yet. If you try one, please [tell us how it went](https://github.com/srijankhatiwada/phone-audio/issues).

To undo it, run the same command with `-Remove` at the end, then turn off Developer Mode.

## What you need

- A 64-bit PC with Windows 11, or Windows 10 version 2004 or later
- Bluetooth on the PC
- An iPhone
- For PC sound on the iPhone: the same Wi-Fi for both
- For calls: Windows 11 with Developer Mode on

Other phones that play audio over Bluetooth should work too, but only an iPhone has been tested.

## Good to know

- **Keep the app open while you listen.** Minimize it and it hides in the system tray.
- **There is a short delay.** That's how Bluetooth audio works, and the app can't remove it. Music is fine. Fast games will feel out of sync.
- **It plays media, not phone calls,** unless you [set up calls](#take-iphone-calls-on-your-pc).
- **Wired headphones work best.** Bluetooth headphones can work too, but they add more delay and may stutter.

## Something not working?

| Problem | Try this |
|---|---|
| The iPhone isn't in the Windows list | Keep **Settings > Bluetooth** open on the iPhone while you search |
| The app says "Waiting for your phone" | Tap your PC's name in the iPhone's Bluetooth list, or click **Try again** |
| It's connected, but there's no sound | Check the volume on both devices, then click **Change** and choose your headphones |
| The sound stutters | Move the phone closer to the PC, and use 5 GHz Wi-Fi if you can |
| Calls stay at "Waiting for your iPhone" | Close Phone Link, which may be using the iPhone's calls, then turn the button off and on |
| The other person can't hear you | Choose a microphone in Windows **Settings > System > Sound > Input**, or use the iPhone's |
| PC sound crackles on the iPhone | Turn on **Smoother sound, more delay** on the iPhone page |
| The iPhone page won't load | Check that both are on the same Wi-Fi. Guest Wi-Fi often blocks devices from reaching each other |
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

It uses the Windows [`AudioPlaybackConnection`](https://learn.microsoft.com/uwp/api/windows.media.audio.audioplaybackconnection) API. Windows handles the audio and plays it through your default output.

**Play PC sound on iPhone** works differently. The app listens to what the PC is playing and sends it over your Wi-Fi to a page in Safari.

- It's encrypted, and it only goes to phones that scanned your code. A code works once and lasts 10 minutes.
- It's off until you click the button, and nothing is recorded or sent to the internet.
- **Forget phones** removes every phone you've let in.

**Calls** use the Windows [`PhoneLineTransportDevice`](https://learn.microsoft.com/uwp/api/windows.applicationmodel.calls.phonelinetransportdevice) API. Names and numbers are only shown in the call window, and never written to the log.

The Bluetooth part and the window are in [PhoneAudio.cs](PhoneAudio.cs). Calls are in [calls](calls). The Wi-Fi part is in [reverse](reverse), and its checks are in [tests](tests).

## License

[MIT](LICENSE). Use it, change it and share it. Just keep the copyright and license notice.

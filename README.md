# SpeakerBalanceKeeper

**I made this tiny Windows app for my own HP laptop with a damaged left speaker. If your laptop has the same problem, you can use it too.**

It keeps the built-in speakers at a fixed left/right balance as you change the master volume — and releases the cut when wired headphones are plugged in.

![Platform: Windows 11](https://img.shields.io/badge/platform-Windows%2011-0078D4)
![License: MIT](https://img.shields.io/badge/license-MIT-green)

[Try it in 60 seconds](#try-it-in-60-seconds) · [How it works](#how-it-works) · [Configuration](#configuration) · [Build from source](#build-from-source)

## The problem

The left speaker on my HP laptop is damaged, so I keep it at a lower level than the right speaker.

Windows 11's default balance control did not solve this for me:

- **It is a one-time channel change, not a fixed proportion.** It does not keep the same left/right balance when I change the master volume.
- **The fix carries over to wired headphones.** My laptop's speakers and 3.5 mm jack share one Realtek combo-jack endpoint. A balance change made for the speakers also changes wired headphones, which should stay equal on both sides.

I wanted to set the balance once and forget it: speakers stay fixed, wired headphones stay normal.

## What I built

SpeakerBalanceKeeper is a small background app that holds the balance I chose for the built-in speakers and gets out of the way when I plug in wired headphones.

- **Keeps the left speaker turned down** — holds the left channel at -30.78 dB relative to the right channel, the same proportion as Left 12% / Right 100% at full volume, as you change the master volume.
- **Restores the balance if Windows resets it** — checks about every second and applies the offset again.
- **Leaves wired headphones balanced** — detects when wired headphones are plugged into the Realtek jack and releases the cut (left = right). Unplug them, and the cut comes back.
- **Leaves other outputs alone** — Bluetooth, USB and HDMI devices are separate endpoints and are never touched. The keeper only controls the Realtek speaker endpoint.
- **Runs without getting in the way** — no window, no tray icon, no installer, no admin rights. One small `.exe` starts when I sign in.

## See it work

From a live test on my HP laptop with Windows 11 and Realtek audio:

```text
2026-12-25 19:02:51  Applied left cut: L=-54.43 dB, R=-23.65 dB, offset=-30.78 dB
2026-12-25 19:27:35  Headphones plugged in - releasing balance (left = right).
2026-12-25 19:27:35  Balance released (headphones): L=-28.66 dB, R=-28.66 dB, offset=0.00 dB
```

When I unplugged the headphones, the keeper logged `Headphones unplugged - speaker balance cut active.` A channel check right after showed `L=-42.35 dB`, `R=-11.56 dB` — an offset of `-30.79 dB` from the speaker cut.

## Try it in 60 seconds

**What you need:** Windows with .NET Framework 4.x (already included in normal Windows installs), and a Realtek speaker endpoint. I tested this on Windows 11; Windows 10 may work but is untested.

1. Download this repo (**Code → Download ZIP**) and unzip it.
2. Copy `SpeakerBalanceKeeper.exe` and `config.ini` into `%LOCALAPPDATA%\SpeakerBalanceKeeper`. Create the folder if it does not exist.
3. Double-click `SpeakerBalanceKeeper.exe`. To start it when you sign in, press `Win + R`, type `shell:startup`, and put a shortcut to the exe in that folder.

No window opens. In **Task Manager → Details** you should see `SpeakerBalanceKeeper.exe`. Open `balance.log` in `%LOCALAPPDATA%\SpeakerBalanceKeeper` and you should see lines ending with `offset=-30.78 dB`.

The exe is not code-signed, so Windows SmartScreen may warn you about an unknown publisher. The full source is in this repo, and you can build it yourself with `build.cmd`.

### Stop or remove it

1. End `SpeakerBalanceKeeper.exe` in **Task Manager → Details**.
2. Delete the shortcut from your Startup folder (`shell:startup`).
3. Optional: delete `%LOCALAPPDATA%\SpeakerBalanceKeeper`. If your speakers are still unbalanced, set the Windows left/right balance back to equal.

## How it works

Every 750 ms, the keeper reads the right-channel level and sets the left channel to `right - left_cut_db`. If Windows or the Realtek driver changes the levels, the keeper puts the offset back.

For wired headphones, it reads the Realtek combo-jack status from the endpoint's `FxProperties` registry value `{3BA0CD54-830F-4551-A6EB-F3EAB68E3700},4`:

- `1` = wired headphones plugged in → left = right
- `0` = internal speakers → apply the left cut

The keeper only opens the configured Realtek render endpoint. Bluetooth, USB and HDMI devices are separate endpoints and are never touched.

## Configuration

The keeper reads its settings from `%LOCALAPPDATA%\SpeakerBalanceKeeper\config.ini`. After editing the file, end `SpeakerBalanceKeeper.exe` in Task Manager and start it again — it only reads `config.ini` at startup.

| Setting | Default | What it does |
| --- | --- | --- |
| `left_cut_db` | `30.78` | How many dB the left channel is turned down relative to the right. Higher = quieter left. Valid range is `0` to `60`. `30.78` matches Left 12% / Right 100% at full volume. |
| `endpoint_id` | commented out | Optional playback endpoint to control. Leave it commented to let the keeper use the built-in endpoint ID and fall back to the first active Realtek "Speaker" endpoint. Set it only if auto-detection picks the wrong device or finds nothing. |

A few things to know:

- **Leave the Windows left/right balance sliders alone while the keeper runs.** Set them equal first. The keeper sets the left channel level directly and will overwrite slider changes.
- **Very low volume:** when the target left level would drop below -56 dB, the endpoint cannot set it. The keeper pauses the cut at very low master volume and applies it again when you raise the volume.
- **Endpoint and headphone detection are Realtek-specific.** On a different audio device, the headphone flag may not exist; in that case the cut stays active even with headphones plugged in.

## Build from source

You only need Windows' built-in .NET Framework compiler. No Visual Studio, packages or admin rights are required.

```bat
build.cmd
```

This rebuilds `SpeakerBalanceKeeper.exe` next to the source. Or run the compiler directly:

```bat
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /out:SpeakerBalanceKeeper.exe SpeakerBalanceKeeper.cs
```

The `SpeakerBalanceKeeper.exe` in this repo is the same binary I use on my laptop.

## When to use something else

- If Windows' own balance setting already works for you, use that. You do not need this app.
- If you want EQ, compression or other sound changes, use Equalizer APO with Peace instead.
- If your laptop does not have a Realtek "Speaker" endpoint, this app probably will not find the right device.
- This does not repair a speaker. It only turns the left channel down.

## Status and limits

SpeakerBalanceKeeper is a personal utility, shared as-is. I built and tested it on my HP laptop running Windows 11 with Realtek audio. It may work on other Realtek laptops, but I have not tested it there.

- Tested on Windows 11 only. Windows 10 may work but is untested.
- Endpoint auto-detection and headphone detection are Realtek-specific.
- The exe is not code-signed, so Windows SmartScreen may show a warning.
- It does not change your default output device, Windows Mono audio setting, or Bluetooth/USB/HDMI devices.
- If a Realtek driver update stops exposing the headphone flag, the cut may stay active on wired headphones until the keeper is stopped.

## Help and contributing

This is a personal project, but issues and pull requests are welcome. If it does not work on your laptop, open an issue with your Windows version and audio device name.

## License

[MIT](LICENSE) © 2026 Arshad Ahmad

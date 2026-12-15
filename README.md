<img src="design/logo/files/board-feed-horizontal.png" alt="Board Feed for NDI®" width="560">

# Board Feed for NDI®

Send a screen, an app window, a webcam or a network camera to your video board over NDI®, at exactly the size the board needs,
and make the DPF file the board's player uses to find it.

Board Feed is a small, free Windows app for schools and venues with video boards whose players can show an NDI
feed (for example a Daktronics DMP player). Pick a source, type the board's size (say 396 × 192), click
**Start feed**, then **Create DPF file**.

**Works with anything that receives NDI.** The feed is a standard NDI® stream, so any NDI receiver can show it: a video
board's player, NDI Studio Monitor, OBS, vMix, a TriCaster, another brand of board. Only the DPF file is
Daktronics-specific; if your board isn't a Daktronics one, pick the feed by name in your receiver and skip that step.

- **Exact size:** the feed is sent at the size you choose, not your screen's size. The picture keeps its proportions:
  it's fitted inside the board's shape with black bars where needed, never stretched, or you send just part of it.
- **Monitors, app windows and cameras:** USB webcams (listed by themselves) and network cameras such as Hudl sports
  cameras (RTSP or RTMP).
- **The DPF file:** one click makes the `.dpf` file that tells the board's player which NDI feed to show.
- **Portable:** unzip and run. `BoardFeed.exe` doesn't need .NET; `ffmpeg.exe` beside it is only for cameras and
  webcams.
- **Private:** no accounts or tracking, and nothing is sent to the internet. It only sends the feed you start, listens
  for NDI feeds on your network, connects to the camera streams you add, saves files where you choose, and keeps its
  settings and a log in `%LOCALAPPDATA%\BoardFeed` (the log never leaves the PC).

[Download Board Feed for Windows](https://boardfeed.menalogic.com/#download) · [What’s new in each release](https://boardfeed.menalogic.com/#release-notes)

## What you need

- Windows 10 or 11 (64-bit).
- The free NDI® Runtime: install **NDI Tools** from [ndi.video/tools](https://ndi.video/tools/). It isn't included
  in Board Feed.
- A network the board's player can reach. The first time you start a feed, Windows may ask whether Board Feed can
  use the network: allow it, or the player can't connect.
- For webcams and camera streams only: `ffmpeg.exe` in the same folder as `BoardFeed.exe` (the release zip includes
  it).

## Send a feed

1. **Source** — Choose **Monitor**, **Window**, **Webcam** or **Camera / Hudl**. **Test pattern** lets you check
   the size without a camera or an open window. While the monitor menu is open, each screen shows its monitor
   number. For a window, only its inside is sent, not the title bar, and it keeps working behind other windows. A
   browser window sends whichever tab is in front.
   - **Area** — Choose **Entire source** or **Select area** to send a crop. On a still picture of the
     source, drag the box's corners or edges, drag inside to move it, or use the mouse wheel. The box keeps the
     board's shape, so the part fills the board with no black bars; **Board size (1:1)** makes it pixel for pixel.
     The part is remembered for that monitor, app or camera.
   - **Webcam** lists connected webcams such as `HD Webcam USB` (virtual cameras such as
     OBS Virtual Camera too). Board Feed asks each webcam for its sharpest smooth size (up to 1920 × 1080 at 30 frames
     a second). Only one program can use a webcam at a time: if Teams, Zoom or the Camera app has it, Board Feed says
     so and picks it up when it's free. **Refresh** finds a webcam plugged in later. With a webcam chosen,
     **Webcam picture** has **Mirror** (flip left to right, like a selfie view) and **Turn** (for a webcam mounted
     sideways or upside down), remembered for each webcam.
   - **Camera / Hudl** opens the camera dialog the first time. To add another, choose **+ Add a camera stream…**. Give it a name and paste its address
     (for a Hudl camera: its Stream URL from the Hudl app, e.g. `rtsp://10.0.0.21/axis-media/media.amp` or
     `rtmp://10.0.0.22/live/tactical`). This PC must be on the camera's network. If the camera drops out, the board
     keeps its last picture and Board Feed reconnects by itself. A password in the address is saved encrypted for your
     Windows account and shown as `•••`. **Edit camera…** changes or removes it.
2. **Board size** — Pick a preset (1080p down to 144p) or **Custom size** (even numbers, 16–1920 × 16–1080), then
   open **Advanced** to pick the frame rate. Choose 30 (the default), 29.97, 60 or 59.94.
   - **Audio** defaults to Silence. You can select just the chosen app, everything this PC plays, or a microphone or line-in. While
     sending, switch to Silence and back to turn the sound off and on. Webcam and camera sound isn't supported yet.
   - **Mouse pointer** is available for windows and monitors. For a webcam this row becomes **Webcam picture**.
3. **Feed name** — Enter a name such as `Board`. Other computers see `YOUR-PC (Board)`.
   Use **Saved setups** to remember a source, area, board size, feed name, picture and audio choices.
   **Use size only** leaves your other choices alone. If two windows share a title, choose the window again.
4. **Start feed** becomes available when a picture is ready. Check the preview and audio first.
   The live screen shows the outgoing picture, elapsed time, measured output frame rate and NDI® connections.
   One receiving app can open multiple connections. **Waiting for receiver** means the feed is running with none.
   Check your video board to confirm what the audience sees.
   - **Freeze picture** holds the outgoing image and keeps audio playing. **Resume video** returns to the source.
   - **Blackout** sends black and mutes audio. If you froze first, **Restore freeze** brings back the held image.
     Check the source before ending blackout. A stalled source may still show its last picture.
   - **Copy name** copies the full NDI® name. Click the preview for a larger view.
   - **Dark mode** changes the controls on this PC without changing the feed.
5. **Create DPF file…** asks how the player should find the feed:
   - **By name** (recommended): `BF-Name YOUR-PC (Board).dpf`. It stays right as long as the feed name and the PC's
     name don't change.
   - **By address**: `BF-IP YOUR-PC (Board).dpf`, pointing straight at the feed, e.g. `src=ndi://192.168.1.50:5961`.
     Try it if a player won't play the feed by name. It stops working if the PC's IP address changes, or if another
     NDI program starts first and takes that port; then make it again.

   Copy the file to the board's player once.

**Stop feed** sends a few transparent frames, then removes the feed. Closing the window asks whether to keep Board
Feed running in the notification area (the feed carries on) or close it. If the window you're sending closes, or the
monitor is disconnected, the feed stops and the app tells you. A minimized or frozen window, a camera that's
reconnecting, or a chosen part that's no longer in the window keeps its last picture on the board until it's back.

**Readable on the board:** the board only has its own pixels (e.g. 396 × 192), so a whole 1920-wide monitor is shrunk
about 5× and normal-size text becomes too small to read. Send less, bigger: **Select area**, a smaller window, or zoom
the content (Ctrl + in a browser).

**Something not working?** About → **Open the log folder** shows `log.txt`: when feeds started and stopped and why,
when receivers connected, camera dropouts, slow frame rates and DPF files saved.

## DPF files for existing NDI® feeds

The second tab makes DPF files for feeds other programs already send (for example NDI Screen Capture or a replay
system). It lists this PC's NDI feeds (tick **Show feeds from other computers too** for the whole network); tick the
ones you want and click **Save DPF files…**. Tick **By address (IP:port)** for files by address instead of by name.

NDI Screen Capture names its feeds after your graphics card and monitor number. Those names can change when monitors
or drivers change; make new DPF files when they do.

## The DPF file

A DPF file is how Daktronics DMP players (DMP-5000 and DMP-8000 series, run from Show Control,
Display Studio or Venus Control Suite) handle a live video input: a small text file the player plays like any other
piece of content. It says where the live video comes from: a capture card, or here an NDI feed. See Daktronics'
article [How to configure live video inputs using a .DPF file](https://www.daktronics.com/en-us/support/kb/DD4548673).

The player ignores the file name; Board Feed starts its files with `BF-Name ` or `BF-IP ` so they're easy to tell
apart from others (characters Windows can't use in file names become spaces). The file is one ASCII line ending in
CRLF, with no byte-order mark. By name:

    src=ndi://*?name=GYM-PC+%28Board%29

The name is form-encoded byte by byte over UTF-8: space → `+`; `A–Z a–z 0–9 * - . _` stay as they are; every other
byte → `%XX` in uppercase hex. So `GYM-PC (Board)` → `GYM-PC+%28Board%29`, and `PC (Café #1)` →
`PC+%28Caf%C3%A9+%231%29`. By address, the line is `src=ndi://<IP address>:<port>`, as NDI reports the feed.

## Build

Needs the .NET 8 SDK.

    dotnet test -c Release
    dotnet publish src/BoardFeed/BoardFeed.csproj -c Release -r win-x64 --self-contained true ^
      -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true ^
      -p:DebugType=None -o publish

That makes `publish\BoardFeed.exe` (about 72 MB, runs without .NET installed). For camera streams, put an
`ffmpeg.exe` next to it (the release uses the LGPL build from FFmpeg-Builds; see `THIRD-PARTY-NOTICES.txt` in the
release zip).

- `src/BoardFeed/`: the app (C#, WinForms). Screens and windows are captured with Windows GDI and resized on all
  processor cores; webcams (DirectShow) and cameras are read with FFmpeg; sending uses the NDI SDK's C API through P/Invoke, with the runtime
  found the way NDI's own apps find it (`NDI_RUNTIME_DIR_V6`, then `_V5`).
- `tests/BoardFeed.Tests/`: the DPF format, output sizes and fitting, the resizer, feed names, webcams, camera addresses,
  settings, and the native struct layouts.
- `tools/ndi-receive/`: a local NDI receiver that reports the exact size, format and frame rate of a feed, for
  checking. `BoardFeed.exe --list <file>` writes the NDI sources it can see.

## License

Board Feed is MIT-licensed: see [LICENSE](LICENSE). The release zip also contains FFmpeg (LGPL v3) and the .NET runtime
(MIT), with their licences and source details in `THIRD-PARTY-NOTICES.txt`. The NDI® Runtime is not part of this
project and has its own licence from NDI.

## Trademarks

NDI® is a registered trademark of Vizrt NDI AB. Daktronics is a trademark of Daktronics, Inc. Hudl is a trademark of
Agile Sports Technologies, Inc. FFmpeg is a trademark of Fabrice Bellard. Board Feed is an independent project; it is
not made, endorsed or supported by Vizrt NDI AB, Daktronics or Hudl.

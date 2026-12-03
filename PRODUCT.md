# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

The product itself is a Windows desktop app (C# / .NET 8, WinForms). This record is for its website,
boardfeed.menalogic.com.

## Stack

Static HTML/CSS, no build step or framework (owner's choice, 2026-12-02). Hosted on Vercel: project `boardfeed` in the
Menalogic team, with a GoDaddy CNAME `boardfeed` pointing to Vercel. The site is `docs/` (tracked in git, except its
Vercel link and token). It went live at https://boardfeed.menalogic.com on 2026-12-03; /dev redirects there. The
Download button stays "coming soon" until the GitHub release is public.

## Users

Two audiences, served equally (owner, 2026-12-02):

- **School staff who aren't AV experts:** athletic directors, coaches, teachers and student helpers who run a gym or
  stadium video board on game night and need it to just work.
- **AV and IT staff** at schools and venues, who already know NDI®, networks and Daktronics software.

The site speaks plainly to the first group first, and keeps technical detail (DPF format, ports, licences, checksums)
easy to find for the second.

## Product Purpose

Board Feed for NDI® sends a monitor, an app window or a network camera (e.g. a Hudl sports camera over RTSP/RTMP) to
a video board as an NDI® feed, at exactly the board's pixel size (e.g. 396 × 192). It also writes the DPF file a
Daktronics DMP player uses to find that feed. Success means a non-expert gets their content on the board without
calling anyone.

## Positioning

- Sends at the board's own pixel size, fitted with black bars or cropped to a chosen part; never stretched.
- Makes the DPF file in one click: byte-for-byte the format Daktronics players expect.
- Free, portable (unzip and run, no installer, no .NET install) and private (no account, telemetry or internet use).
- Works with any NDI® receiver; only the DPF file is Daktronics-specific.

## Operating Context

- A Windows 10/11 PC on the same network as the board's player, often in a press box or gym office, used on game
  nights.
- Needs NDI® Tools (free, from ndi.video), which can't be bundled. `ffmpeg.exe` comes in the zip, for cameras.
- Typical flow: pick a source, type the board's size, Start feed, Create DPF file, copy it to the player once.
- Windows SmartScreen warns on first run, because the exe isn't code-signed. The firewall prompt must be allowed.

## Capabilities and Constraints

- **Distribution:** free public download (owner, 2026-12-02). Since 2026-12-03 the repo Menalogic/BoardFeedForNDI is
  public, and each version is a GitHub release with the zip attached. The site's Download button links to the release asset.
  Each new release and deploy still needs the owner's go-ahead.
- **Release:** 1.2.2 (2026-12-03: clearer when ffmpeg.exe is missing; 1.2.0 added the new layout, LIVE badge, webcam mirror/turn), `BoardFeed-1.2.2-win-x64.zip`, 119 MB, with `BoardFeed.exe`,
  `ffmpeg.exe` (LGPL v3 build) and licences.
- **Webcams:** listed under their own "Webcams" heading (above "Camera streams") as "Webcam: <name>", up to 1920 × 1080, sent at 30 fps.
  - No webcam or camera sound yet.
  - Only one program can use a webcam at a time.
  - `ffmpeg.exe` is needed for webcams and camera streams.
- **Licence:** MIT, © Menalogic Technologies LLC. FFmpeg is LGPL v3, with its source links in
  `THIRD-PARTY-NOTICES.txt`.
  - As of 1.2.0 the notice relies only on the exact source links (FFmpeg commit b19b76de55, FFmpeg-Builds commit
    451e14d). The "ask on GitHub issues" fallback was removed. Hosting a copy of that source next to the download is
    optional.
- **Terminology:**
  - "DPF file", never "DMP file"; DMP is only the player.
  - "Board Feed for NDI®"; write NDI® with the registered mark wherever the name is displayed.
  - "Hudl" as the brand spells it.
  - "Video board", not "LED board" (owner, 2026-12-03). People read "LED board" as a fixed-digit scoreboard; Board
    Feed is for video boards. Don't use LED-panel or dot-matrix imagery for the same reason.
- **The site itself:** no trackers, no cookies, no analytics.

## Brand Commitments

- **Name:** "Board Feed for NDI®". Don't start it with "NDI", and keep "Daktronics" and "DMP" out of it.
- **Required notice:** "NDI® is a registered trademark of Vizrt NDI AB." Link to ndi.video near where NDI is used.
  - Also state independence: not made, endorsed or supported by Vizrt NDI AB, Daktronics or Hudl.
- **Logo** (`design/logo/`, chosen by the owner 2026-12-01): a monitor whose picture goes up (orange arrow) into a wide
  video board with "exact fit" corner marks. Navy #122A47, orange #FF8A00.
  - It was rebuilt as vector art by `make-logo.cjs`; the wordmark uses Inter, converted to outlines.
- **Voice:** plain words, short sentences, no jargon without an explanation. App messages say what happened and what to do.
- **Privacy:** never show the owner's real PC name (or other private names) in public screenshots. Use a neutral name
  like GYM-CONTROL or GYM-PC.

## Evidence on Hand

- **App screenshots** (1.0.0, fake scoreboard, PC name painted out) in `docs/dev/img/`: main screen, part picker,
  sending.
  - Taken with `tools/ndi-receive/site-shots.ps1` and `BF_DEMO=1`, then cleaned with `tools/ndi-receive/redact.py`.
  - No Board view screenshot yet.
- **Logo files** in `design/logo/files/` (SVG, PNG 16–512 px, lockups, `.ico`).
- **README.md and the release README.txt:** the factual source for features, requirements and the DPF format.
- **None:** no customers, testimonials, usage numbers, press or school names. Don't invent any.

## Product Principles

1. **Works on game night.** Every page and message should help a non-expert succeed without help.
2. **Exact and honest.** State real sizes, versions, checksums and limits; never overclaim.
3. **Private by default.** No tracking in the app or on the site; no private names in public material.
4. **Respect the trademarks.** Use NDI®, Daktronics and Hudl correctly, with clear independence.
5. **Small and portable.** No installers, accounts or extra services unless they're truly needed.

## Accessibility & Inclusion

No specific requirement has been set. Readers include non-technical staff, often on school PCs or phones, so plain
language and readable contrast matter.

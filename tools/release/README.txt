Board Feed for NDI® 1.3.0
==========================

Quick start
-----------
1. Install the free NDI® Tools from https://ndi.video/tools/ on Windows 10 or 11
   (64-bit). Allow Board Feed on the network your video board uses.
2. Extract the entire ZIP and open BoardFeed.exe. Keep ffmpeg.exe in the same
   folder for webcams and network cameras.
3. Select Monitor, Window, Webcam or Camera / Hudl. For a Hudl camera, paste its
   Stream URL. Use Test pattern to check the size without sharing a desktop.
4. Set the board size in pixels, such as 396 × 192. Select area lets you crop
   the source to fit. Name the feed and check the picture. Open Advanced for
   audio or frame rate. Choose Saved setups to use these settings again.
5. Click Start feed when the preview is ready. Select the feed by name on your
   receiver. For a Daktronics player, click Create DPF file… and copy the file
   to the player. By name is recommended. By address is also available.
6. Look at the video board to confirm the picture. One receiver can open more
   than one NDI® connection. The frame rate counts outgoing frames, including
   repeated pictures. Waiting for receiver means no connections are reported.

During a game
-------------
Freeze picture holds the image while audio continues. Resume video returns
to the source. Blackout sends black and mutes the feed. If you froze first,
Restore freeze brings back that picture. Check the source before ending
blackout. A stalled source may still show its last picture.

Stop feed stops the output and its sound. A webcam can stay active for the
preview. Select a different source or minimize the app to release it.

Upgrading from 1.2.2
--------------------
Stop your feed and close the old copy, including any copy in the notification
area. Extract this ZIP into a new folder. Run BoardFeed.exe using the same
Windows account on the same PC to reuse your settings. Check the picture
and audio before starting. When window titles match, choose the right one.

Guide and release notes
-----------------------
https://boardfeed.menalogic.com/#release-notes
For troubleshooting, choose About, then Open the log folder.
Settings and logs stay in %LOCALAPPDATA%\BoardFeed.

Licences
--------
Board Feed uses the MIT licence (LICENSE.txt). The ZIP includes FFmpeg under
LGPL v3 (FFmpeg-LICENSE.txt, GPL-3.0.txt) and the .NET runtime under MIT
(DotNet-LICENSE.txt, DotNet-ThirdPartyNotices.txt). See THIRD-PARTY-NOTICES.txt
for details and source links.

NDI® is a registered trademark of Vizrt NDI AB. Board Feed is an independent
project. Vizrt NDI AB, Daktronics and Hudl do not make, endorse or support it.

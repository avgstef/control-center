# avgstef_native.dll

`avgstef_native.c`, without other parts. It reads frame times and network traffic per program from Windows' own event
tracing, and tests the graphics card by writing, reading and calculating while it checks every result. Nothing is loaded
into a game. `build.sh native` builds only this file.

# PawnIO_setup.exe

The setup of [PawnIO](https://pawnio.eu) by namazso, unchanged from
[LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 0.9.6. avgstef starts it only when
the user asks for motherboard fan control, and checks its SHA-256 first.

# avgstef_video.dll

Plays the short, silent game clips. avgstef brings its own decoder because Windows Media Player, which WPF needs for
video, is missing on slimmed-down Windows versions (AtlasOS, N editions, Windows Server).

The library is `avgstef_video.c` together with parts of [FFmpeg](https://github.com/FFmpeg/FFmpeg) 7.1.6 (libavformat,
libavcodec, libswscale and libavutil), configured without GPL or non-free parts. FFmpeg and this library are used under
the [GNU Lesser General Public License 2.1 or later](COPYING.LGPLv2.1). You can change and rebuild it with `build.sh`
and replace the file next to `avgstef.exe` in your own build. It opens local files only and has no network support.

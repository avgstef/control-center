# avgstef_video.dll

Plays the short, silent game clips. avgstef brings its own decoder because Windows Media Player, which WPF needs for
video, is missing on slimmed-down Windows versions (AtlasOS, N editions, Windows Server).

The library is `avgstef_video.c` together with parts of [FFmpeg](https://github.com/FFmpeg/FFmpeg) 7.1 (libavformat,
libavcodec, libswscale and libavutil), configured without GPL or non-free parts. FFmpeg and this library are used under
the [GNU Lesser General Public License 2.1 or later](COPYING.LGPLv2.1). You can change and rebuild it with `build.sh`
and replace the file next to `avgstef.exe` in your own build. It opens local files only and has no network support.

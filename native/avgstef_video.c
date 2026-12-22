/*
 * avgstef_video: plays short, silent clips without Windows Media Player, which slimmed-down Windows versions do not have.
 * A thin layer over FFmpeg's libavformat, libavcodec and libswscale (LGPL 2.1 or later); see README.md in this folder.
 */
#include <libavcodec/avcodec.h>
#include <libavformat/avformat.h>
#include <libavutil/imgutils.h>
#include <libavutil/pixdesc.h>
#include <libswscale/swscale.h>

#ifdef _WIN32
#define API __declspec(dllexport)
#else
#define API __attribute__((visibility("default")))
#endif

typedef struct Clip
{
    AVFormatContext *format;
    AVCodecContext *codec;
    struct SwsContext *scale;
    AVFrame *frame;
    AVPacket *packet;
    int stream;
    int width, height;             /* of the pictures handed out */
    int from_width, from_height, from_format;
    double unit;                   /* seconds per tick */
    double start;                  /* time of the first picture */
    double shown;                  /* time of the picture handed out last, or -1 */
    int ended;
    int frames;                    /* pictures decoded since the start or the last jump back */
} Clip;

API void avgstef_clip_close(Clip *clip)
{
    if (!clip)
        return;
    sws_freeContext(clip->scale);
    av_frame_free(&clip->frame);
    av_packet_free(&clip->packet);
    avcodec_free_context(&clip->codec);
    avformat_close_input(&clip->format);
    av_free(clip);
}

/* Opens a clip. Pictures are never larger than max_width x max_height. Returns NULL and an FFmpeg error code on failure. */
API Clip *avgstef_clip_open(const char *path, int max_width, int max_height, int threads, int *width, int *height, double *seconds, int *error)
{
    const AVCodec *decoder = NULL;
    int result = AVERROR(ENOMEM);
    Clip *clip;
    AVStream *stream;
    av_log_set_level(AV_LOG_QUIET);
    clip = av_mallocz(sizeof(*clip));
    if (!clip)
        goto fail;
    if ((result = avformat_open_input(&clip->format, path, NULL, NULL)) < 0)
        goto fail;
    if ((result = avformat_find_stream_info(clip->format, NULL)) < 0)
        goto fail;
    if ((result = av_find_best_stream(clip->format, AVMEDIA_TYPE_VIDEO, -1, -1, &decoder, 0)) < 0)
        goto fail;
    clip->stream = result;
    stream = clip->format->streams[clip->stream];
    for (unsigned i = 0; i < clip->format->nb_streams; i++)
        clip->format->streams[i]->discard = (int)i == clip->stream ? AVDISCARD_DEFAULT : AVDISCARD_ALL;
    result = AVERROR(ENOMEM);
    if (!(clip->codec = avcodec_alloc_context3(decoder)))
        goto fail;
    if ((result = avcodec_parameters_to_context(clip->codec, stream->codecpar)) < 0)
        goto fail;
    clip->codec->thread_count = threads;
    if ((result = avcodec_open2(clip->codec, decoder, NULL)) < 0)
        goto fail;
    result = AVERROR_INVALIDDATA;
    if (clip->codec->width <= 0 || clip->codec->height <= 0 || max_width < 16 || max_height < 16)
        goto fail;
    clip->width = clip->codec->width;
    clip->height = clip->codec->height;
    if (clip->width > max_width)
    {
        clip->height = (int)av_rescale(clip->height, max_width, clip->width);
        clip->width = max_width;
    }
    if (clip->height > max_height)
    {
        clip->width = (int)av_rescale(clip->width, max_height, clip->height);
        clip->height = max_height;
    }
    clip->width = FFMAX(2, clip->width & ~1);
    clip->height = FFMAX(2, clip->height & ~1);
    clip->unit = av_q2d(stream->time_base);
    clip->start = clip->shown = -1;
    result = AVERROR(ENOMEM);
    if (!(clip->frame = av_frame_alloc()) || !(clip->packet = av_packet_alloc()))
        goto fail;
    *width = clip->width;
    *height = clip->height;
    *seconds = clip->format->duration > 0 ? clip->format->duration / (double)AV_TIME_BASE : 0;
    *error = 0;
    return clip;
fail:
    *error = result;
    avgstef_clip_close(clip);
    return NULL;
}

static int next_frame(Clip *clip)
{
    for (;;)
    {
        int result = avcodec_receive_frame(clip->codec, clip->frame);
        if (result != AVERROR(EAGAIN))
            return result;
        if (clip->ended)
            return AVERROR_EOF;
        do
        {
            av_packet_unref(clip->packet);
            result = av_read_frame(clip->format, clip->packet);
        } while (result >= 0 && clip->packet->stream_index != clip->stream);
        if (result < 0)
        {
            clip->ended = 1;
            avcodec_send_packet(clip->codec, NULL);
        }
        else
        {
            /* A damaged part is skipped; the next one usually plays. */
            avcodec_send_packet(clip->codec, clip->packet);
            av_packet_unref(clip->packet);
        }
    }
}

/*
 * Writes the next picture as BGRA and its time in seconds since the start of the clip. Pictures closer than min_step
 * seconds to the last one are left out. Returns 1 for a picture, 2 for the first picture after starting over, or an
 * error below 0.
 */
API int avgstef_clip_next(Clip *clip, uint8_t *pixels, int stride, double min_step, double *time)
{
    int again = 0;
    for (;;)
    {
        double at;
        int result = next_frame(clip);
        if (result == AVERROR_EOF)
        {
            if (clip->frames == 0)
                return AVERROR_INVALIDDATA; /* nothing in it could be shown */
            avcodec_flush_buffers(clip->codec);
            if ((result = avformat_seek_file(clip->format, -1, INT64_MIN, clip->format->start_time == AV_NOPTS_VALUE ? 0 : clip->format->start_time, INT64_MAX, 0)) < 0
                && (result = av_seek_frame(clip->format, clip->stream, 0, AVSEEK_FLAG_BACKWARD | AVSEEK_FLAG_BYTE)) < 0)
                return result;
            clip->ended = 0;
            clip->frames = 0;
            clip->shown = clip->start = -1;
            again = 1;
            continue;
        }
        if (result < 0)
            return result;
        clip->frames++;
        at = clip->frame->best_effort_timestamp == AV_NOPTS_VALUE ? clip->shown + 1.0 / 30 : clip->frame->best_effort_timestamp * clip->unit;
        if (clip->start < 0)
            clip->start = at;
        at -= clip->start;
        if (clip->shown >= 0 && at - clip->shown < min_step)
            continue;
        clip->shown = at;
        if (!clip->scale || clip->from_width != clip->frame->width || clip->from_height != clip->frame->height || clip->from_format != clip->frame->format)
        {
            int hd = clip->frame->colorspace == AVCOL_SPC_BT709 || (clip->frame->colorspace == AVCOL_SPC_UNSPECIFIED && clip->frame->height >= 720);
            clip->from_width = clip->frame->width;
            clip->from_height = clip->frame->height;
            clip->from_format = clip->frame->format;
            sws_freeContext(clip->scale);
            clip->scale = sws_getContext(clip->from_width, clip->from_height, clip->from_format, clip->width, clip->height, AV_PIX_FMT_BGRA,
                                         SWS_BILINEAR, NULL, NULL, NULL);
            if (!clip->scale)
                return AVERROR(EINVAL);
            sws_setColorspaceDetails(clip->scale, sws_getCoefficients(hd ? SWS_CS_ITU709 : SWS_CS_ITU601), clip->frame->color_range == AVCOL_RANGE_JPEG,
                                     sws_getCoefficients(SWS_CS_DEFAULT), 1, 0, 1 << 16, 1 << 16);
        }
        {
            uint8_t *planes[4] = {pixels, NULL, NULL, NULL};
            int strides[4] = {stride, 0, 0, 0};
            sws_scale(clip->scale, (const uint8_t *const *)clip->frame->data, clip->frame->linesize, 0, clip->from_height, planes, strides);
        }
        av_frame_unref(clip->frame);
        *time = at;
        return again ? 2 : 1;
    }
}

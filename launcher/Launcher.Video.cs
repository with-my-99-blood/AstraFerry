using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Forms;

namespace RemoteInput
{
    internal struct VideoPresetSpec
    {
        internal readonly string Id;
        internal readonly string Label;
        internal readonly int Width;
        internal readonly int Fps;
        internal readonly int BitrateKbps;
        internal readonly string DefaultEncoder;

        internal VideoPresetSpec(string id, string label, int width, int fps, int bitrateKbps, string defaultEncoder)
        {
            Id = id;
            Label = label;
            Width = width;
            Fps = fps;
            BitrateKbps = bitrateKbps;
            DefaultEncoder = defaultEncoder;
        }
    }

    internal struct VideoSettings
    {
        internal readonly int Width;
        internal readonly int Fps;
        internal readonly int BitrateKbps;
        internal readonly string Encoder;

        internal VideoSettings(int width, int fps, int bitrateKbps, string encoder)
        {
            Width = width;
            Fps = fps;
            BitrateKbps = bitrateKbps;
            Encoder = encoder;
        }

        internal string MatchingPresetId()
        {
            for (int i = 0; i < Launcher.VideoPresets.Length; i++)
            {
                var p = Launcher.VideoPresets[i];
                if (p.Width == Width && p.Fps == Fps && p.BitrateKbps == BitrateKbps &&
                    (p.DefaultEncoder == null || p.DefaultEncoder == Encoder))
                    return p.Id;
            }
            return null;
        }

        internal void AppendHostArguments(List<string> args)
        {
            string presetId = MatchingPresetId();
            if (!String.IsNullOrEmpty(presetId))
            {
                args.Add("--profile");
                args.Add(presetId);
            }
            args.Add("--width");
            args.Add(Width.ToString(CultureInfo.InvariantCulture));
            args.Add("--fps");
            args.Add(Fps.ToString(CultureInfo.InvariantCulture));
            args.Add("--bitrate");
            args.Add(BitrateKbps.ToString(CultureInfo.InvariantCulture));
            args.Add("--encoder");
            args.Add(Encoder);
        }

        internal string FormatHostArguments()
        {
            var args = new List<string>(10);
            AppendHostArguments(args);
            return " " + String.Join(" ", args.ToArray());
        }
    }

    internal sealed partial class Launcher
    {
        internal static readonly VideoPresetSpec[] VideoPresets =
        {
            new VideoPresetSpec("balanced", Ui("流畅 · 720p / 60帧", "Smooth · 720p / 60 FPS"), 1280, 60, 5000, null),
            new VideoPresetSpec("quality", Ui("清晰 · 1080p / 60帧", "Clear · 1080p / 60 FPS"), 1920, 60, 12000, null),
            new VideoPresetSpec("ultra", Ui("超清 · 1440p / 60帧", "Ultra · 1440p / 60 FPS"), 2560, 60, 20000, null),
            new VideoPresetSpec("data-saver", Ui("省流 · 720p / 30帧", "Saver · 720p / 30 FPS"), 1280, 30, 2500, null),
            new VideoPresetSpec("compatible", Ui("兼容 · 720p / 30帧 (VP8)", "VP8 · 720p / 30 FPS"), 1280, 30, 3000, "vp8"),
        };

        private static readonly int[] VideoWidthOptions = { 1280, 1600, 1920, 2560 };
        private static readonly string[] VideoWidthLabels = { "720p (1280)", "900p (1600)", "1080p (1920)", "1440p · 2K (2560)" };
        private static readonly int[] VideoFpsOptions = { 30, 45, 60, 90, 120 };
        private static readonly string[] VideoFpsLabels = { Ui("30 帧/秒", "30 FPS"), Ui("45 帧/秒", "45 FPS"), Ui("60 帧/秒", "60 FPS"), Ui("90 帧/秒", "90 FPS"), Ui("120 帧/秒", "120 FPS") };
        private static readonly int[] VideoBitrateOptions = { 2500, 3000, 5000, 8000, 12000, 16000, 20000, 25000, 30000 };
        private static readonly string[] VideoBitrateLabels = { "2.5 Mb/s", "3 Mb/s", "5 Mb/s", "8 Mb/s", "12 Mb/s", "16 Mb/s", "20 Mb/s", "25 Mb/s", "30 Mb/s" };
        private static readonly string[] VideoEncoderIds = { "auto", "software", "vp8" };
        private static readonly string[] VideoEncoderLabels = { Ui("自动选择", "Automatic"), Ui("软件编码", "Software"), Ui("VP8 兼容", "VP8 compatibility") };

        private int CustomPresetIndex { get { return VideoPresets.Length; } }

        private void InitializeVideoControls()
        {
            var presetLabels = new string[VideoPresets.Length + 1];
            for (int i = 0; i < VideoPresets.Length; i++)
                presetLabels[i] = VideoPresets[i].Label;
            presetLabels[VideoPresets.Length] = Ui("自定义", "Custom");

            ConfigureVideoChoice(videoProfile, Ui("画面档位", "Video preset"), presetLabels);
            ConfigureVideoChoice(videoResolution, Ui("分辨率上限", "Resolution limit"), VideoWidthLabels);
            ConfigureVideoChoice(videoFps, Ui("目标帧率", "Target FPS"), VideoFpsLabels);
            ConfigureVideoChoice(videoBitrate, Ui("目标码率", "Target bitrate"), VideoBitrateLabels);
            ConfigureVideoChoice(videoEncoder, Ui("视频编码方式", "Video encoder"), VideoEncoderLabels);

            ApplyVideoSettings(VideoPresets[0].Width, VideoPresets[0].Fps, VideoPresets[0].BitrateKbps, VideoEncoderIds[0]);
        }

        private VideoSettings CurrentVideoSettings()
        {
            int widthIdx = ClampIndex(videoResolution.SelectedIndex, VideoWidthOptions.Length);
            int fpsIdx = ClampIndex(videoFps.SelectedIndex, VideoFpsOptions.Length);
            int bitrateIdx = ClampIndex(videoBitrate.SelectedIndex, VideoBitrateOptions.Length);
            int encoderIdx = ClampIndex(videoEncoder.SelectedIndex, VideoEncoderIds.Length);
            return new VideoSettings(
                VideoWidthOptions[widthIdx],
                VideoFpsOptions[fpsIdx],
                VideoBitrateOptions[bitrateIdx],
                VideoEncoderIds[encoderIdx]);
        }

        private static int ClampIndex(int index, int length)
        {
            if (index < 0 || index >= length)
                return 0;
            return index;
        }

        private static int FindPresetIndex(string presetId)
        {
            for (int i = 0; i < VideoPresets.Length; i++)
                if (VideoPresets[i].Id == presetId)
                    return i;
            return -1;
        }

        private void HandleVideoPresetChanged()
        {
            if (updatingVideo)
                return;
            int idx = videoProfile.SelectedIndex;
            if (idx >= 0 && idx < VideoPresets.Length)
            {
                var preset = VideoPresets[idx];
                string encoder = preset.DefaultEncoder ?? CurrentVideoSettings().Encoder;
                ApplyVideoSettings(preset.Width, preset.Fps, preset.BitrateKbps, encoder);
            }
            else
            {
                UpdateVideoTip();
                UpdateButtons();
            }
        }

        private void HandleVideoDetailChanged()
        {
            if (updatingVideo)
                return;
            SyncVideoPresetSelection();
            UpdateVideoTip();
            UpdateButtons();
        }

        private bool ApplyVideoSettings(int width, int fps, int bitrateKbps, string encoder)
        {
            int widthIdx = Array.IndexOf(VideoWidthOptions, width);
            int fpsIdx = Array.IndexOf(VideoFpsOptions, fps);
            int bitrateIdx = Array.IndexOf(VideoBitrateOptions, bitrateKbps);
            int encoderIdx = Array.IndexOf(VideoEncoderIds, encoder);
            if (widthIdx < 0 || fpsIdx < 0 || bitrateIdx < 0 || encoderIdx < 0)
                return false;

            updatingVideo = true;
            try
            {
                videoResolution.SelectedIndex = widthIdx;
                videoFps.SelectedIndex = fpsIdx;
                videoBitrate.SelectedIndex = bitrateIdx;
                videoEncoder.SelectedIndex = encoderIdx;
                SyncVideoPresetSelection();
            }
            finally
            {
                updatingVideo = false;
            }
            UpdateVideoTip();
            UpdateButtons();
            return true;
        }

        private bool ApplyLegacyVideoPreset(string profileId, string encoderId)
        {
            int idx = FindPresetIndex(profileId);
            int encIdx = Array.IndexOf(VideoEncoderIds, encoderId);
            if (idx < 0 || encIdx < 0)
                return false;
            var preset = VideoPresets[idx];
            string encoder = preset.DefaultEncoder ?? VideoEncoderIds[encIdx];
            return ApplyVideoSettings(preset.Width, preset.Fps, preset.BitrateKbps, encoder);
        }

        private void SyncVideoPresetSelection()
        {
            var current = CurrentVideoSettings();
            string matched = current.MatchingPresetId();
            int targetIdx = matched != null ? FindPresetIndex(matched) : CustomPresetIndex;
            bool previous = updatingVideo;
            updatingVideo = true;
            try
            {
                videoProfile.SelectedIndex = targetIdx;
            }
            finally
            {
                updatingVideo = previous;
            }
        }

        private void UpdateVideoTip()
        {
            var settings = CurrentVideoSettings();
            string resText = settings.Width == 2560 ? "1440p (2K)"
                : settings.Width == 1920 ? "1080p"
                : settings.Width == 1600 ? "900p" : "720p";
            string bitrateText = (settings.BitrateKbps % 1000 == 0)
                ? (settings.BitrateKbps / 1000).ToString(CultureInfo.InvariantCulture) + " Mb/s"
                : (settings.BitrateKbps / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " Mb/s";
            string encoderText = settings.Encoder == "software"
                ? Ui("软件编码（H.264，CPU 负载较高）", "Software H.264 (higher CPU use)")
                : settings.Encoder == "vp8"
                    ? Ui("VP8 兼容编码", "VP8 compatibility")
                    : Ui("自动选择（优先零拷贝硬件 H.264）", "Auto (prefer GPU H.264)");
            videoTip.Text = String.Format(
                CultureInfo.InvariantCulture,
                Ui("{0} · {1}帧/秒 · 目标 {2} · {3}。各项参数可在高级设置中独立调整。", "{0} · {1} FPS · target {2} · {3}. Adjust each option under Advanced."),
                resText, settings.Fps, bitrateText, encoderText);
        }
    }
}

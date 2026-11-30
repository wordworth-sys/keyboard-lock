using System;
using System.Drawing;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 方案 B 布局度量：设计坐标系 288×308（紧凑硬件方砖），运行时按 DPI 等比缩放到设备像素。
    /// 全部矩形以面板左上角为原点，单位已含 scale。
    /// </summary>
    public sealed class AluMetrics
    {
        public const float DesignWidth = 288f;
        public const float DesignHeight = 308f;

        private const float ChassisRadius = 16f;
        private const float WinSlotRadius = 7f;
        private const float WinKeyRadius = 5f;
        private const float KeyWellRadius = 7f;
        private const float KeycapRadius = 5f;
        private const float DialOuterDiameter = 142f;
        private const float DialRingDiameter = 126f;
        private const float DialDiscDiameter = 114f;
        private const float ScopeBarRadius = 17f;
        private const float ScopeSegmentRadius = 14f;

        public readonly float Scale;

        public readonly RectangleF Chassis;
        public readonly RectangleF ChassisContent;
        public readonly RectangleF TitleBar;

        public readonly RectangleF WindowTitle;
        public readonly RectangleF WinSlot;
        public readonly RectangleF MinimizeButton;
        public readonly RectangleF CloseButton;

        public readonly PointF DialCenter;
        public readonly RectangleF DialOuter;
        public readonly RectangleF DialRing;
        public readonly RectangleF DialDisc;
        public readonly float DialOuterRadiusPx;
        public readonly float DialRingRadiusPx;
        public readonly float DialDiscRadiusPx;

        public readonly RectangleF ScopeBar;
        public readonly float ScopeSegmentWidth;
        public readonly float ScopeBarRadiusPx;
        public readonly float ScopeSegmentRadiusPx;

        public readonly RectangleF Footer;

        public readonly float ChassisRadiusPx;
        public readonly float WinSlotRadiusPx;
        public readonly float WinKeyRadiusPx;
        public readonly float KeyWellRadiusPx;
        public readonly float KeycapRadiusPx;

        private AluMetrics(float scale, Size size)
        {
            Scale = scale;

            Chassis = new RectangleF(0f, 0f, size.Width, size.Height);
            ChassisContent = Rect(1f, 1f, DesignWidth - 2f, DesignHeight - 2f, scale);
            TitleBar = Rect(1f, 1f, DesignWidth - 2f, 36f, scale);
            WindowTitle = Rect(1f, 7f, DesignWidth - 2f, 23f, scale);

            WinSlot = Rect(222f, 8f, 52f, 22f, scale);
            MinimizeButton = Rect(224f, 10f, 23f, 18f, scale);
            CloseButton = Rect(250f, 10f, 23f, 18f, scale);

            DialCenter = new PointF(144f * scale, 122f * scale);
            DialOuter = Rect(144f - DialOuterDiameter / 2f, 122f - DialOuterDiameter / 2f,
                DialOuterDiameter, DialOuterDiameter, scale);
            DialRing = Rect(144f - DialRingDiameter / 2f, 122f - DialRingDiameter / 2f,
                DialRingDiameter, DialRingDiameter, scale);
            DialDisc = Rect(144f - DialDiscDiameter / 2f, 122f - DialDiscDiameter / 2f,
                DialDiscDiameter, DialDiscDiameter, scale);

            DialOuterRadiusPx = DialOuterDiameter / 2f * scale;
            DialRingRadiusPx = DialRingDiameter / 2f * scale;
            DialDiscRadiusPx = DialDiscDiameter / 2f * scale;

            ScopeBar = Rect(20f, 212f, 248f, 34f, scale);
            ScopeSegmentWidth = 248f / 3f * scale;
            ScopeBarRadiusPx = ScopeBarRadius * scale;
            ScopeSegmentRadiusPx = ScopeSegmentRadius * scale;

            Footer = Rect(20f, 260f, 248f, 34f, scale);

            ChassisRadiusPx = ChassisRadius * scale;
            WinSlotRadiusPx = WinSlotRadius * scale;
            WinKeyRadiusPx = WinKeyRadius * scale;
            KeyWellRadiusPx = KeyWellRadius * scale;
            KeycapRadiusPx = KeycapRadius * scale;
        }

        /// <summary>按实际控件尺寸换算度量；宽度是唯一缩放基准（固定 288:308）。</summary>
        public static AluMetrics FromSize(Size size)
        {
            float scale = size.Width <= 0 ? 1f : size.Width / DesignWidth;
            if (scale <= 0f)
                scale = 1f;
            return new AluMetrics(scale, size);
        }

        /// <summary>电源圆盘严格圆形命中：圆外四角透明区不误触。</summary>
        public bool DialContains(Point point)
        {
            float dx = point.X - DialCenter.X;
            float dy = point.Y - DialCenter.Y;
            return dx * dx + dy * dy <= DialOuterRadiusPx * DialOuterRadiusPx;
        }

        /// <summary>三段药丸的命中索引：0=内置，1=全部，2=外接；未命中返回 -1。</summary>
        public int ScopeSegmentAt(Point point)
        {
            if (!ScopeBar.Contains(point))
                return -1;

            float relative = (point.X - ScopeBar.Left) / ScopeSegmentWidth;
            if (relative < 0f || relative >= 3f)
                return -1;
            return (int)relative;
        }

        /// <summary>取第 index 段（0..2）的圆角矩形，可按内部缩进收边。</summary>
        public RectangleF ScopeSegmentRect(int index, float insetPx)
        {
            float left = ScopeBar.Left + index * ScopeSegmentWidth + insetPx;
            float right = ScopeBar.Left + (index + 1) * ScopeSegmentWidth - insetPx;
            return new RectangleF(left, ScopeBar.Top + insetPx, Math.Max(1f, right - left),
                Math.Max(1f, ScopeBar.Height - insetPx * 2f));
        }

        private static RectangleF Rect(float x, float y, float w, float h, float scale)
        {
            return new RectangleF(x * scale, y * scale, w * scale, h * scale);
        }
    }
}

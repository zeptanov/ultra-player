using System;

namespace Ultra.Core
{
    /// <summary>Volume scaling helpers. In «logarithmic» mode the slider and the step keys use a
    /// logarithmic taper: the mpv volume stays 0..130 %, but slider position p (0..1) maps to
    /// volume = 130 * (10^p - 1) / 9, so equal slider travel changes loudness by an equal
    /// ratio and 100 % sits at ~90 % of the track (the top 10 % is the 100–130 % boost).</summary>
    internal static class VolumeCurve
    {
        public const double Max = 130.0;
        private const double K = 9.0;

        /// <summary>mpv volume (0..130) → normalized slider position (0..1).</summary>
        public static double VolumeToPosition(double vol)
        {
            vol = Math.Max(0, Math.Min(Max, vol));
            return Math.Log10(1 + K * vol / Max);
        }

        /// <summary>Normalized slider position (0..1) → mpv volume (0..130).</summary>
        public static double PositionToVolume(double pos)
        {
            pos = Math.Max(0, Math.Min(1, pos));
            return Max * (Math.Pow(10, pos) - 1) / K;
        }

        /// <summary>Logarithmic step: deltaPos is a fraction of the slider travel (e.g. 0.05 = 5 %).
        /// A step up from full silence is nudged to an audible minimum so the first press is heard.</summary>
        public static double Step(double volume, double deltaPos)
        {
            double pos = VolumeToPosition(volume) + deltaPos;
            double v = PositionToVolume(pos);
            if (volume <= 0.5 && deltaPos > 0) v = Math.Max(v, 4.0);
            return Math.Max(0, Math.Min(Max, v));
        }
    }
}

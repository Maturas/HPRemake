namespace Unreal.Formats.Audio.Mpeg
{
    /// <summary>
    /// Constant tables of MPEG audio Layer II (ISO/IEC 11172-3 Annex B, ISO/IEC 13818-3 Annex B).
    /// All values are data from the standards; no transcendental function is evaluated at run time, so
    /// decoding is bit-identical on every platform (.NET, Mono, IL2CPP).
    /// </summary>
    internal static class Layer2Tables
    {
        /// <summary>Layer II bit rates in kbit/s by bitrate_index (0 = free format, 15 = forbidden). ISO 11172-3 2.4.2.3.</summary>
        public static readonly int[] BitrateMpeg1 = { 0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384, -1 };
        /// <summary>ISO 13818-3 2.4.2.3 (Layer II at the lower sampling frequencies).</summary>
        public static readonly int[] BitrateLsf = { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, -1 };
        public static readonly int[] RateMpeg1 = { 44100, 48000, 32000 };
        public static readonly int[] RateMpeg2 = { 22050, 24000, 16000 };
        /// <summary>"MPEG-2.5" (unofficial extension) rates; accepted with the LSF allocation table.</summary>
        public static readonly int[] RateMpeg25 = { 11025, 12000, 8000 };

        /// <summary>One quantization class of ISO 11172-3 Table B.4.</summary>
        public readonly struct QuantClass
        {
            public readonly int Levels;
            /// <summary>Bits per codeword: one codeword holds 3 samples when grouped, else one sample.</summary>
            public readonly int Bits;
            public readonly bool Grouped;
            public QuantClass(int levels, int bits, bool grouped) { Levels = levels; Bits = bits; Grouped = grouped; }
        }

        static QuantClass Q(int levels)
        {
            switch (levels)
            {
                case 3: return new QuantClass(3, 5, true);
                case 5: return new QuantClass(5, 7, true);
                case 9: return new QuantClass(9, 10, true);
                default:
                    int bits = 0;
                    while ((1 << bits) - 1 < levels) bits++;
                    return new QuantClass(levels, bits, false); // levels = 2^bits - 1
            }
        }

        /// <summary>One allocation table: per subband the nbal width and the class for each allocation index (index 0 = no bits).</summary>
        public sealed class AllocTable
        {
            public readonly string Name;
            public readonly int SbLimit;
            public readonly int[] NBal;
            public readonly QuantClass[][] Classes;

            public AllocTable(string name, params (int count, int[] levels)[] groups)
            {
                Name = name;
                int n = 0;
                foreach (var g in groups) n += g.count;
                SbLimit = n;
                NBal = new int[n];
                Classes = new QuantClass[n][];
                int sb = 0;
                foreach (var g in groups)
                {
                    int nbal = 0;
                    while ((1 << nbal) < g.levels.Length + 1) nbal++;
                    var cls = new QuantClass[1 << nbal];
                    for (int i = 0; i < g.levels.Length; i++) cls[i + 1] = Q(g.levels[i]);
                    for (int k = 0; k < g.count; k++, sb++)
                    {
                        NBal[sb] = nbal;
                        Classes[sb] = cls;
                    }
                }
            }
        }

        static readonly int[] A0 = { 3, 7, 15, 31, 63, 127, 255, 511, 1023, 2047, 4095, 8191, 16383, 32767, 65535 };
        static readonly int[] A1 = { 3, 5, 7, 9, 15, 31, 63, 127, 255, 511, 1023, 2047, 4095, 8191, 65535 };
        static readonly int[] A2 = { 3, 5, 7, 9, 15, 31, 65535 };
        static readonly int[] A3 = { 3, 5, 65535 };
        static readonly int[] C0 = { 3, 5, 9, 15, 31, 63, 127, 255, 511, 1023, 2047, 4095, 8191, 16383, 32767 };
        static readonly int[] C1 = { 3, 5, 9, 15, 31, 63, 127 };
        static readonly int[] L0 = { 3, 5, 7, 9, 15, 31, 63, 127, 255, 511, 1023, 2047, 4095, 8191, 16383 };
        static readonly int[] L1 = { 3, 5, 9, 15, 31, 63, 127 };
        static readonly int[] L2 = { 3, 5, 9 };

        /// <summary>ISO 11172-3 Table B.2a: sblimit 27 (48 kHz 56..192 kbit/s per channel; 44.1/32 kHz 56..80).</summary>
        public static readonly AllocTable TableA = new AllocTable("B.2a", (3, A0), (8, A1), (12, A2), (4, A3));
        /// <summary>ISO 11172-3 Table B.2b: sblimit 30 (44.1/32 kHz, 96..192 kbit/s per channel, free format).</summary>
        public static readonly AllocTable TableB = new AllocTable("B.2b", (3, A0), (8, A1), (12, A2), (7, A3));
        /// <summary>ISO 11172-3 Table B.2c: sblimit 8 (48/44.1 kHz, 32..48 kbit/s per channel).</summary>
        public static readonly AllocTable TableC = new AllocTable("B.2c", (2, C0), (6, C1));
        /// <summary>ISO 11172-3 Table B.2d: sblimit 12 (32 kHz, 32..48 kbit/s per channel).</summary>
        public static readonly AllocTable TableD = new AllocTable("B.2d", (2, C0), (10, C1));
        /// <summary>ISO 13818-3 Table B.1: sblimit 30, every bit rate of the lower sampling frequencies.</summary>
        public static readonly AllocTable TableLsf = new AllocTable("13818-3 B.1", (4, L0), (7, L1), (19, L2));

        /// <summary>
        /// ISO 11172-3 2.4.2.3 / Annex B: Layer II table selection. MPEG-1 picks by sampling frequency and bit rate
        /// per channel; MPEG-2 LSF always uses 13818-3 Table B.1.
        /// </summary>
        public static AllocTable Select(bool lsf, int sampleRate, int kbps, int channels)
        {
            if (lsf) return TableLsf;
            if (kbps == 0) return TableB; // free format (not used by HP data)
            int perChannel = kbps / channels;
            if (perChannel <= 48) return sampleRate == 32000 ? TableD : TableC;
            if (perChannel <= 80) return TableA;
            return sampleRate == 48000 ? TableA : TableB;
        }

        /// <summary>
        /// ISO 11172-3 Table B.1 scalefactors: 2.0 * 2^(-i/3), i = 0..62 (63 is not used by encoders; it gets
        /// the same formula). Built from exact powers of two times the literals 2^0, 2^(-1/3), 2^(-2/3).
        /// </summary>
        public static readonly double[] ScaleFactors = BuildScaleFactors();

        static double[] BuildScaleFactors()
        {
            double[] frac = { 1.0, 0.7937005259840998, 0.6299605249474366 };
            var t = new double[64];
            double pow2 = 2.0;
            for (int i = 0; i < 64; i++)
            {
                if (i > 0 && i % 3 == 0) pow2 *= 0.5;
                t[i] = pow2 * frac[i % 3];
            }
            return t;
        }

        /// <summary>
        /// cos(j*pi/64) for j = 0..32 (literals, for platform-independent results). Used to build the matrixing
        /// coefficients N[i][k] = cos((16 + i)(2k + 1) pi / 64) of ISO 11172-3 Annex A, Figure A.2.
        /// </summary>
        static readonly double[] CosPi64 =
        {
            1.0, 0.9987954562051724, 0.9951847266721969, 0.989176509964781, 0.9807852804032304,
            0.970031253194544, 0.9569403357322088, 0.9415440651830208, 0.9238795325112867,
            0.9039892931234433, 0.881921264348355, 0.8577286100002721, 0.8314696123025452,
            0.8032075314806449, 0.773010453362737, 0.7409511253549592, 0.7071067811865476,
            0.6715589548470183, 0.6343932841636455, 0.5956993044924335, 0.5555702330196023,
            0.5141027441932217, 0.4713967368259978, 0.4275550934302822, 0.38268343236508984,
            0.33688985339222005, 0.29028467725446233, 0.24298017990326398, 0.19509032201612833,
            0.14673047445536175, 0.09801714032956077, 0.049067674327418126, 0.0,
        };

        /// <summary>cos(j * pi / 64) for any integer j, from the 33 literals.</summary>
        public static double Cos64(int j)
        {
            j %= 128;
            if (j < 0) j += 128;
            if (j > 64) j = 128 - j;                        // cos(2pi - x) = cos x
            return j <= 32 ? CosPi64[j] : -CosPi64[64 - j]; // cos(pi - x) = -cos x
        }

        /// <summary>
        /// ISO 11172-3 Table B.3, synthesis window D[i], i = 0..511, in units of 1/65536 (every printed value of the
        /// table, 9 decimals, is n/65536 rounded). Cross-checked against the same window stored as float32 in the
        /// game's own audio driver, Galaxy.dll@0x1063df30 (rows j = 0..16 of D[j + 32k], each row stored twice;
        /// rows 17..31 follow from D[512 - i] = -D[i]).
        /// </summary>
        public static readonly int[] WindowInt =
        {
            0, -1, -1, -1, -1, -1, -1, -2, -2, -2, -2, -3, -3, -4, -4, -5,
            -5, -6, -7, -7, -8, -9, -10, -11, -13, -14, -16, -17, -19, -21, -24, -26,
            -29, -31, -35, -38, -41, -45, -49, -53, -58, -63, -68, -73, -79, -85, -91, -97,
            -104, -111, -117, -125, -132, -139, -147, -154, -161, -169, -176, -183, -190, -196, -202, -208,
            213, 218, 222, 225, 227, 228, 228, 227, 224, 221, 215, 208, 200, 189, 177, 163,
            146, 127, 106, 83, 57, 29, -2, -36, -72, -111, -153, -197, -244, -294, -347, -401,
            -459, -519, -581, -645, -711, -779, -848, -919, -991, -1064, -1137, -1210, -1283, -1356, -1428, -1498,
            -1567, -1634, -1698, -1759, -1817, -1870, -1919, -1962, -2001, -2032, -2057, -2075, -2085, -2087, -2080, -2063,
            2037, 2000, 1952, 1893, 1822, 1739, 1644, 1535, 1414, 1280, 1131, 970, 794, 605, 402, 185,
            -45, -288, -545, -814, -1095, -1388, -1692, -2006, -2330, -2663, -3004, -3351, -3705, -4063, -4425, -4788,
            -5153, -5517, -5879, -6237, -6589, -6935, -7271, -7597, -7910, -8209, -8491, -8755, -8998, -9219, -9416, -9585,
            -9727, -9838, -9916, -9959, -9966, -9935, -9863, -9750, -9592, -9389, -9139, -8840, -8492, -8092, -7640, -7134,
            6574, 5959, 5288, 4561, 3776, 2935, 2037, 1082, 70, -998, -2122, -3300, -4533, -5818, -7154, -8540,
            -9975, -11455, -12980, -14548, -16155, -17799, -19478, -21189, -22929, -24694, -26482, -28289, -30112, -31947, -33791, -35640,
            -37489, -39336, -41176, -43006, -44821, -46617, -48390, -50137, -51853, -53534, -55178, -56778, -58333, -59838, -61289, -62684,
            -64019, -65290, -66494, -67629, -68692, -69679, -70590, -71420, -72169, -72835, -73415, -73908, -74313, -74630, -74856, -74992,
            75038, 74992, 74856, 74630, 74313, 73908, 73415, 72835, 72169, 71420, 70590, 69679, 68692, 67629, 66494, 65290,
            64019, 62684, 61289, 59838, 58333, 56778, 55178, 53534, 51853, 50137, 48390, 46617, 44821, 43006, 41176, 39336,
            37489, 35640, 33791, 31947, 30112, 28289, 26482, 24694, 22929, 21189, 19478, 17799, 16155, 14548, 12980, 11455,
            9975, 8540, 7154, 5818, 4533, 3300, 2122, 998, -70, -1082, -2037, -2935, -3776, -4561, -5288, -5959,
            6574, 7134, 7640, 8092, 8492, 8840, 9139, 9389, 9592, 9750, 9863, 9935, 9966, 9959, 9916, 9838,
            9727, 9585, 9416, 9219, 8998, 8755, 8491, 8209, 7910, 7597, 7271, 6935, 6589, 6237, 5879, 5517,
            5153, 4788, 4425, 4063, 3705, 3351, 3004, 2663, 2330, 2006, 1692, 1388, 1095, 814, 545, 288,
            45, -185, -402, -605, -794, -970, -1131, -1280, -1414, -1535, -1644, -1739, -1822, -1893, -1952, -2000,
            2037, 2063, 2080, 2087, 2085, 2075, 2057, 2032, 2001, 1962, 1919, 1870, 1817, 1759, 1698, 1634,
            1567, 1498, 1428, 1356, 1283, 1210, 1137, 1064, 991, 919, 848, 779, 711, 645, 581, 519,
            459, 401, 347, 294, 244, 197, 153, 111, 72, 36, 2, -29, -57, -83, -106, -127,
            -146, -163, -177, -189, -200, -208, -215, -221, -224, -227, -228, -228, -227, -225, -222, -218,
            213, 208, 202, 196, 190, 183, 176, 169, 161, 154, 147, 139, 132, 125, 117, 111,
            104, 97, 91, 85, 79, 73, 68, 63, 58, 53, 49, 45, 41, 38, 35, 31,
            29, 26, 24, 21, 19, 17, 16, 14, 13, 11, 10, 9, 8, 7, 7, 6,
            5, 5, 4, 4, 3, 3, 2, 2, 2, 2, 1, 1, 1, 1, 1, 1,
        };
    }
}

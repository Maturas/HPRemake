using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Unreal.Formats.Audio;
using Unreal.Formats.Core;

namespace HP.Convert.Commands
{
    /// <summary>
    /// Every Sound and Music export (+ loose Sounds\*.wav, Sounds\wavs\*.wav) to 16-bit PCM WAV:
    ///   audio\sounds\&lt;PackageDir&gt;\&lt;Group.Name&gt;.wav  (+ the original .mp2 payload next to it)
    ///   audio\sounds\_loose\&lt;file&gt;.wav
    ///   audio\music\&lt;Name&gt;.wav (+ .mp2)
    ///   audio\manifest.csv
    /// Folder and file naming follows tools/hp1/sounds.py and music.py, so outputs line up with work\hp1.
    /// </summary>
    public sealed class AudioCommand : ICommand
    {
        public string Name => "audio";
        public string Description => "sounds + music -> PCM WAV (own MP2/EA-XA decoders, Ogg via NVorbis), original .mp2 kept, manifest.csv";
        public int Order => 30;

        sealed class Row
        {
            public string Kind, PackageFile, Package, Path, Format, Codec, File, Error;
            public int Rate, Channels, Frames = -1, LoopStart = -1, LoopEnd = -1, PayloadBytes;
            public double Duration, StoredDuration;
            public bool Looping, Smpl;
        }

        public int Run(ConvertContext ctx)
        {
            string root = ctx.Dir("audio");
            string soundDir = Path.Combine(root, "sounds");
            string musicDir = Path.Combine(root, "music");
            var files = ctx.Game.Packages.AllPackageFiles.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            var rows = new List<Row>();
            int soundExports = 0, musicExports = 0;

            foreach (var file in files)
            {
                Package pkg;
                try { pkg = Package.Load(file); }
                catch (Exception ex) { ctx.Fail(file, ex); rows.Add(new Row { Kind = "package", PackageFile = Path.GetFileName(file), Error = ex.Message }); continue; }
                string fileName = Path.GetFileName(file);
                bool fileMatches = Matches(ctx.Only, fileName);

                var sounds = pkg.Exports.Where(e => e.ClassName == "Sound" && e.SerialSize > 0 &&
                                                    (fileMatches || Matches(ctx.Only, e.Path))).ToList();
                if (sounds.Count > 0)
                {
                    soundExports += sounds.Count;
                    string dir = Path.Combine(soundDir, AudioNames.PackageDirName(file, files));
                    Directory.CreateDirectory(dir);
                    var names = AudioNames.UniqueNames(sounds.Select(e => AudioNames.SafeName(e.Path)));
                    var part = new Row[sounds.Count];
                    Parallel.For(0, sounds.Count, i =>
                        part[i] = ConvertSound(ctx, pkg, sounds[i], Path.Combine(dir, names[i]), root));
                    rows.AddRange(part);
                }

                var music = pkg.Exports.Where(e => e.ClassName == "Music" && e.SerialSize > 0 &&
                                                   (fileMatches || Matches(ctx.Only, e.Path))).ToList();
                if (music.Count > 0)
                {
                    musicExports += music.Count;
                    Directory.CreateDirectory(musicDir);
                    var part = new Row[music.Count];
                    Parallel.For(0, music.Count, i =>
                    {
                        var e = music[i];
                        part[i] = ConvertMusic(ctx, pkg, e, Path.Combine(musicDir, AudioNames.MusicName(file, e.Name, e.Path)), root);
                    });
                    rows.AddRange(part);
                }
            }

            // Loose WAV files (HP1: Sounds\*.wav + Sounds\wavs\*.wav = 4).
            int loose = 0;
            string snd = PackageSet.FindDirIgnoreCase(ctx.Game.Root, "Sounds");
            if (snd != null)
            {
                var looseFiles = Directory.GetFiles(snd, "*.wav").ToList();
                string wavs = PackageSet.FindDirIgnoreCase(snd, "wavs");
                if (wavs != null) looseFiles.AddRange(Directory.GetFiles(wavs, "*.wav"));
                foreach (var f in looseFiles.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    if (!Matches(ctx.Only, Path.GetFileName(f)) && !Matches(ctx.Only, "_loose")) continue;
                    loose++;
                    var row = new Row { Kind = "loose", PackageFile = "(loose)", Package = "(loose)",
                                        Path = Path.GetRelativePath(ctx.Game.Root, f), Format = "WAV" };
                    try
                    {
                        var data = File.ReadAllBytes(f);
                        var w = WaveFile.Parse(data);
                        var pcm = w.Decode(data);
                        string dst = Path.Combine(soundDir, "_loose", Path.GetFileName(f));
                        Directory.CreateDirectory(Path.GetDirectoryName(dst));
                        File.WriteAllBytes(dst, data);
                        Fill(row, "RiffWave", pcm, w.Seconds, w.Loops.Count > 0, data.Length, dst, root);
                        row.Smpl = w.Loops.Count > 0;
                    }
                    catch (Exception ex) { row.Error = ex.Message; ctx.Fail(f, ex); }
                    rows.Add(row);
                }
            }

            // Loose streamed music (HP2: Music\*.ogg, played by Actor.PlayMusic through vorbisfile) → music\<name>.wav.
            int oggFiles = 0;
            string mus = PackageSet.FindDirIgnoreCase(ctx.Game.Root, "Music");
            if (mus != null)
            {
                var oggs = Directory.GetFiles(mus, "*.ogg").Where(f => Matches(ctx.Only, Path.GetFileName(f)))
                                    .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
                oggFiles = oggs.Count;
                if (oggs.Count > 0) Directory.CreateDirectory(musicDir);
                var part = new Row[oggs.Count];
                Parallel.For(0, oggs.Count, i =>
                {
                    string f = oggs[i];
                    var row = new Row { Kind = "music", PackageFile = "(loose)", Package = "(loose)",
                                        Path = Path.GetRelativePath(ctx.Game.Root, f), Format = "ogg" };
                    try
                    {
                        var data = File.ReadAllBytes(f);
                        var pcm = OggVorbis.Decode(data);
                        string dst = Path.Combine(musicDir, Path.GetFileNameWithoutExtension(f) + ".wav");
                        File.WriteAllBytes(dst, WaveFile.ToBytes(pcm));
                        Fill(row, "OggVorbis", pcm, 0, false, data.Length, dst, root);
                    }
                    catch (Exception ex) { row.Error = ex.Message; ctx.Fail(f, ex); }
                    part[i] = row;
                });
                rows.AddRange(part);
            }

            WriteManifest(Path.Combine(root, "manifest.csv"), rows);

            var ok = rows.Where(r => r.Error == null).ToList();
            int failures = rows.Count - ok.Count;
            int soundsOk = ok.Count(r => r.Kind == "sound"), looseOk = ok.Count(r => r.Kind == "loose");
            int mp2 = ok.Count(r => r.Kind == "sound" && r.Codec == "MpegLayer2");
            int wav = ok.Count(r => r.Kind == "sound" && r.Codec == "RiffWave");
            int xa = ok.Count(r => r.Kind == "sound" && r.Codec == "EaXa");
            int musicOk = ok.Count(r => r.Kind == "music");
            ctx.Log($"sounds: {soundExports} exports + {loose} loose WAV = {soundsOk + looseOk} written, " +
                    $"{rows.Count(r => (r.Kind == "sound" || r.Kind == "loose") && r.Error != null)} failures");
            ctx.Log($"  decoded: {mp2} MP2 (Layer II), {wav} RIFF PCM, {xa} EA-XA; looping {ok.Count(r => r.Kind != "music" && r.Looping)}, " +
                    $"WAV with smpl loop {ok.Count(r => r.Smpl)}");
            ctx.Log($"music: {musicOk}/{musicExports + oggFiles} decoded ({musicExports} Music exports, {oggFiles} loose Ogg Vorbis)");
            ctx.Report($"audio: sounds {soundsOk + looseOk}/{soundExports + loose} ({mp2} MP2, {wav} PCM, {xa} EA-XA), " +
                       $"music {musicOk}/{musicExports + oggFiles} ({ok.Count(r => r.Codec == "OggVorbis")} Ogg), failures {failures}");
            foreach (var g in ok.Where(r => r.Kind != "loose").GroupBy(r => $"{r.Kind} {r.Codec} {r.Rate} Hz {r.Channels} ch").OrderByDescending(g => g.Count()))
                ctx.Log($"  {g.Count(),5}  {g.Key}");
            var mpegRows = ok.Where(r => r.Codec == "MpegLayer2" && r.StoredDuration > 0).ToList();
            if (mpegRows.Count > 0)
            {
                var diffs = mpegRows.Select(r => (int)Math.Round(r.Frames - r.StoredDuration * r.Rate)).ToList();
                ctx.Log($"  MP2 decoded frames - stored frames (UncompressedLength): min {diffs.Min()}, max {diffs.Max()}, " +
                        $"most common {diffs.GroupBy(x => x).OrderByDescending(g => g.Count()).First().Key} " +
                        $"({diffs.GroupBy(x => x).OrderByDescending(g => g.Count()).First().Count()}/{diffs.Count})");
            }
            return failures;
        }

        Row ConvertSound(ConvertContext ctx, Package pkg, ExportEntry e, string basePath, string root)
        {
            var row = new Row { Kind = "sound", PackageFile = Path.GetFileName(pkg.FilePath), Package = pkg.Name, Path = e.Path };
            try
            {
                var s = Sound.Read(pkg, e);
                row.Format = s.Format;
                var pcm = s.Decode();
                string wavPath = basePath + ".wav";
                if (s.Codec == SoundCodec.RiffWave)
                    WriteSegment(wavPath, s.Payload); // already PCM: keep the original RIFF (incl. smpl/cue) byte-exact
                else
                    File.WriteAllBytes(wavPath, WaveFile.ToBytes(pcm));
                if (s.Codec == SoundCodec.MpegLayer2)
                    WriteSegment(basePath + ".mp2", s.Payload);
                Fill(row, s.Codec.ToString(), pcm, s.StoredDuration, s.IsLooping, s.PayloadLength, wavPath, root);
                row.Smpl = s.Wave != null && s.Wave.Loops.Count > 0;
            }
            catch (Exception ex)
            {
                row.Error = ex.Message;
                ctx.Fail($"{pkg.Name}.{e.Path}", ex);
            }
            return row;
        }

        Row ConvertMusic(ConvertContext ctx, Package pkg, ExportEntry e, string basePath, string root)
        {
            var row = new Row { Kind = "music", PackageFile = Path.GetFileName(pkg.FilePath), Package = pkg.Name, Path = e.Path };
            try
            {
                var m = Music.Read(pkg, e);
                row.Format = m.Format;
                var pcm = m.Decode();
                string wavPath = basePath + ".wav";
                File.WriteAllBytes(wavPath, WaveFile.ToBytes(pcm));
                WriteSegment(basePath + ".mp2", m.Payload);
                Fill(row, m.Codec.ToString(), pcm, m.StoredDuration, false, m.PayloadLength, wavPath, root);
            }
            catch (Exception ex)
            {
                row.Error = ex.Message;
                ctx.Fail($"{pkg.Name}.{e.Path}", ex);
            }
            return row;
        }

        static void Fill(Row row, string codec, PcmAudio pcm, double stored, bool looping, int payload, string file, string root)
        {
            row.Codec = codec;
            row.Rate = pcm.SampleRate;
            row.Channels = pcm.Channels;
            row.Frames = pcm.Frames;
            row.Duration = pcm.Duration;
            row.StoredDuration = stored;
            row.Looping = looping;
            row.LoopStart = pcm.LoopStart;
            row.LoopEnd = pcm.LoopEnd;
            row.PayloadBytes = payload;
            row.File = Path.GetRelativePath(root, file).Replace('\\', '/');
        }

        static void WriteSegment(string path, ArraySegment<byte> seg)
        {
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            fs.Write(seg.Array, seg.Offset, seg.Count);
        }

        static bool Matches(string only, string s) =>
            string.IsNullOrEmpty(only) || s.IndexOf(only, StringComparison.OrdinalIgnoreCase) >= 0;

        static void WriteManifest(string path, List<Row> rows)
        {
            var inv = CultureInfo.InvariantCulture;
            using var w = new StreamWriter(path, false, new UTF8Encoding(false));
            w.WriteLine("kind,package_file,package,name,format,codec,rate,channels,samples,duration,stored_duration,loop,loop_start,loop_end,payload_bytes,file,error");
            foreach (var r in rows)
                w.WriteLine(string.Join(",", r.Kind, Csv(r.PackageFile), Csv(r.Package), Csv(r.Path), Csv(r.Format), r.Codec,
                    r.Rate, r.Channels, r.Frames, r.Duration.ToString("0.######", inv), r.StoredDuration.ToString("0.######", inv),
                    r.Looping ? 1 : 0, r.LoopStart, r.LoopEnd, r.PayloadBytes, Csv(r.File), Csv(r.Error)));
        }

        static string Csv(string s) =>
            s == null ? "" : s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}

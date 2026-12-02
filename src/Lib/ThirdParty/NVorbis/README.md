# NVorbis 0.10.5 (third-party)

* **What:** a fully managed Ogg Vorbis decoder (C#), used to decode HP2's streamed music (`Music\*.ogg`).
* **Version / source:** NVorbis 0.10.5 by Andrew Ward, NuGet package `NVorbis.0.10.5.nupkg` (project
  https://github.com/NVorbis/NVorbis), file `lib/netstandard2.0/NVorbis.dll`, unmodified.
  SHA-256 of the DLL: `d4fd7a6a7b8672b30f77de08c0256dbcbd0d3eee07b78554ebce97741aa7a819`.
* **Licence:** MIT, see `LICENSE` (copied from the package).
* **Approved by:** the owner (decision HD3, 2026-11-12: use an existing Ogg Vorbis library instead of writing a decoder).
* **Use:** only behind `Unreal.Formats.Audio.IOggDecoder` (Unreal.Formats itself has no dependency); the
  implementation `HP.Convert.NVorbisOggDecoder` references this DLL with a `<Reference HintPath>`. Its dependencies
  (System.Memory, System.ValueTuple) are part of netstandard2.1 / .NET, no NuGet packages are added.

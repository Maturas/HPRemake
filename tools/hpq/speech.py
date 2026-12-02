r"""HPQ PC speech/stream survey: EA 'SCHl' streams in Audio\<lang>\DAT.DAT (and .mus/.tgq audio).
Stream = blocks {char tag[4], u32 size (incl. 8-byte header)}: SCHl (header), SCCl (u32 block count),
SCDl (u32 samples in block, then codec data), SCEl (end). SCHl body: 'PT' + u16 platform, then a tag list
{u8 tag, u8 len, len bytes big-endian value}; 0xFD starts the audio sub-header, 0xFF ends it.
Audio tags (EA 'PT' header, public knowledge): 0x80 version, 0x82 channels, 0x83 codec1, 0x84 sample rate,
0x85 sample count, 0xA0 codec2 (0x04 = MicroTalk 10:1 'MT10', 0x0A = EA-XA, 0x03 = EA-XA int ...).
Missing 0x84 -> platform default (22050 on PC). Survey only: no decoding.
Usage: python -I speech.py survey <DAT.DAT>"""
import sys, struct, collections


def pt_tags(d, o, end):
    assert d[o:o + 2] == b'PT', d[o:o + 4]
    o += 4; tags = {}
    while o < end:
        t = d[o]; o += 1
        if t == 0xFF: break
        if t in (0xFC, 0xFD, 0xFE): continue
        n = d[o]; o += 1
        tags[t] = int.from_bytes(d[o:o + n], 'big'); o += n
    return tags


def survey(path):
    d = open(path, 'rb').read()
    o = 0; streams = 0; codec = collections.Counter(); rate = collections.Counter(); ch = collections.Counter()
    samples = 0; bits = 0; dsamp = 0; bad = 0; gaps = 0
    while o < len(d) - 8:
        tag, sz = struct.unpack_from('<4sI', d, o)
        if tag != b'SCHl':
            o += 4; gaps += 1; continue
        t = pt_tags(d, o + 8, o + sz); streams += 1
        codec[t.get(0xA0)] += 1; rate[t.get(0x84, 22050)] += 1; ch[t.get(0x82, 1)] += 1
        samples += t.get(0x85, 0)
        o += sz
        while o < len(d) - 8:
            tag, sz = struct.unpack_from('<4sI', d, o)
            if sz < 8: bad += 1; break
            if tag == b'SCDl':
                dsamp += struct.unpack_from('<I', d, o + 8)[0]; bits += (sz - 12) * 8
            o += sz
            if tag == b'SCEl': break
        o = (o + 3) & ~3
    print('streams', streams, 'codec2', dict(codec), 'rate', dict(rate), 'channels', dict(ch), 'bad', bad, 'skipped words', gaps)
    print('samples(hdr)', samples, 'samples(blocks)', dsamp, 'hours %.2f' % (samples / 22050 / 3600),
          'bits/sample %.2f' % (bits / max(1, dsamp)))


if __name__ == '__main__':
    survey(sys.argv[2])

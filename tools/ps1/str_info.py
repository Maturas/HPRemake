"""Identify a PS1 STR movie extracted as raw 2336-byte sectors (subheader + data).
Reports video frame count / size / fps estimate and XA audio parameters. python -I str_info.py <file.STR>"""
import struct, sys
d = open(sys.argv[1], 'rb').read()
n = len(d) // 2336
vid = aud = other = 0; frames = set(); dims = set(); coding = set(); last = 0
for i in range(n):
    s = d[i * 2336:(i + 1) * 2336]
    sub = s[0:4]
    if sub[2] & 4:
        aud += 1; coding.add(sub[3])
    elif struct.unpack_from('<H', s, 8)[0] == 0x0160:
        vid += 1
        st, typ, secno, nsec, frame, fsize, w, h = struct.unpack_from('<HHHHIIHH', s, 8)
        frames.add(frame); dims.add((w, h)); last = max(last, frame)
    else:
        other += 1
print('sectors', n, 'video', vid, 'audio', aud, 'other', other)
print('frames', len(frames), 'last frame no', last, 'dims', dims)
for c in coding:
    print('XA coding 0x%02X: %s, %d Hz, %d-bit' % (c, 'stereo' if c & 1 else 'mono', 18900 if c & 4 else 37800, 8 if c & 16 else 4))
if frames:
    secs = n / 150.0
    print('duration at 2x speed (150 sectors/s): %.2f s -> %.2f fps' % (secs, len(frames) / secs))

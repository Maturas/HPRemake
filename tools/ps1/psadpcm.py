"""Sony SPU ADPCM (VAG body) decoder -> 16-bit PCM. 16-byte blocks: byte0 = shift | filter<<4, byte1 = flags
(1 = end, 2 = loop region, 4 = loop start), 14 bytes = 28 4-bit samples."""
import struct, wave
import numpy as np

F = [(0, 0), (60, 0), (115, -52), (98, -55), (122, -60)]

def decode(data, state=(0, 0), stop_at_end=False):
    """returns (int16 numpy array, end_state, flags list)"""
    n = len(data) // 16
    out = np.zeros(n * 28, np.int16)
    s1, s2 = state
    flags = []
    k = 0
    for b in range(n):
        blk = data[b * 16:b * 16 + 16]
        shift = blk[0] & 15; filt = min(blk[0] >> 4, 4)
        flags.append(blk[1])
        f0, f1 = F[filt]
        for i in range(2, 16):
            for nib in (blk[i] & 15, blk[i] >> 4):
                s = nib << 12
                if s & 0x8000: s -= 0x10000
                s = (s >> shift) + ((s1 * f0 + s2 * f1 + 32) >> 6) if shift <= 12 else ((s1 * f0 + s2 * f1 + 32) >> 6)
                s = max(-32768, min(32767, s))
                out[k] = s; k += 1
                s2, s1 = s1, s
        if stop_at_end and blk[1] & 1:
            return out[:k], (s1, s2), flags
    return out, (s1, s2), flags

def write_wav(path, pcm, rate, channels=1):
    with wave.open(path, 'wb') as w:
        w.setnchannels(channels); w.setsampwidth(2); w.setframerate(rate)
        w.writeframes(pcm.astype('<i2').tobytes())

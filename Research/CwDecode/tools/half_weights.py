"""CwDeepWeak.bin in half precision (2026-12-27): 2 bytes a number in place of 4, magic CWD2 -> CWH2.
HolyLogger makes full floats of it on loading (CwDeepNet.Load).

  python half_weights.py <in CWD2.bin> <out CWH2.bin>
"""
import sys
import numpy as np

raw = open(sys.argv[1], "rb").read()
head = 4 + 11 * 4
assert raw[:4] == b"CWD2", "not a CWD2 file"
w = np.frombuffer(raw[head:], dtype="<f4")
h = w.astype("<f2")
assert np.isfinite(h).all(), "a number too big for half precision"
open(sys.argv[2], "wb").write(b"CWH2" + raw[4:head] + h.tobytes())
print(f"{w.size} numbers, largest {np.abs(w).max():.3f}, worst change {np.abs(w - h.astype('f4')).max():.2e}")

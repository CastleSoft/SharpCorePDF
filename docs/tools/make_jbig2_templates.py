"""Writes the committed template-1, template-2 and template-3 JBIG2 fixtures.

Run with:  python docs/tools/make_jbig2_templates.py [<output-dir>]

No JBIG2 encoder here writes a generic region other than template 0 (`jbig2enc` hardcodes it), so this script
carries the arithmetic encoder it needs: `encode_bit`/`byteout`/`encode_final` are a port of `jbig2enc`'s
`jbig2arith.cc`, and the three context models are the ones `jbig2dec`'s `jbig2_decode_generic_template{1,2,3}_unopt`
decode. The encoder is held to two readings before it is trusted: the template-0 stream it produces is byte-identical
to `jbig2enc`'s own (21 bytes, checked below), and `jbig2dec` decodes every stream it writes to the bitmap committed
beside it (`docs/tools/validate-jbig2.py`, check 14). Running this script again reproduces the committed bytes.

The fixture is the same 16 x 16 bitmap as the other JBIG2 fixtures (`ccitt-expected.bin`), so every path — MMR,
template 0 with and without typical prediction, and templates 1-3 — is held to the same bitmap.
"""

import sys
from pathlib import Path

Qe = [0x5601,0x3401,0x1801,0x0AC1,0x0521,0x0221,0x5601,0x5401,0x4801,0x3801,
      0x3001,0x2401,0x1C01,0x1601,0x5601,0x5401,0x5101,0x4801,0x3801,0x3401,
      0x3001,0x2801,0x2401,0x2201,0x1C01,0x1801,0x1601,0x1401,0x1201,0x1101,
      0x0AC1,0x09C1,0x08A1,0x0521,0x0441,0x02A1,0x0221,0x0141,0x0111,0x0085,
      0x0049,0x0025,0x0015,0x0009,0x0005,0x0001,0x5601]
NMPS = [1,2,3,4,5,38,7,8,9,10,11,12,13,29,15,16,17,18,19,20,21,22,23,24,25,26,27,28,29,30,
        31,32,33,34,35,36,37,38,39,40,41,42,43,44,45,45,46]
NLPS = [1,6,9,12,29,33,6,14,14,14,17,18,20,21,14,14,15,16,17,18,19,19,20,21,22,23,24,25,26,27,
        28,29,30,31,32,33,34,35,36,37,38,39,40,41,42,43,46]
SWITCH = [1,0,0,0,0,0,1,0,0,0,0,0,0,0,1,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,
          0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0]

# Build the encoder's 92-entry table from the same 46 states jbig2enc uses. Index 0..45 is the
# mps=0 half; 47..91 is the mps=1 (switched) half; index 46 is never produced.
MPS_TARGET = [0] * 92
LPS_TARGET = [0] * 92
for _k in range(46):
    MPS_TARGET[_k] = NMPS[_k]
    LPS_TARGET[_k] = NLPS[_k] + (46 if SWITCH[_k] else 0)
    MPS_TARGET[46 + _k] = NMPS[_k] + 46
    LPS_TARGET[46 + _k] = NLPS[_k] if SWITCH[_k] else NLPS[_k] + 46

Q92 = [0] * 92
for _k in range(46):
    Q92[_k] = Qe[_k]
    Q92[46 + _k] = Qe[_k]

class MQ:
    def __init__(self):
        self.a = 0x8000
        self.c = 0
        self.ct = 12
        self.bp = -1
        self.b = 0
        self.out = bytearray()
        self.context = bytearray(1 << 16)

    def emit(self):
        self.out.append(self.b & 0xFF)

    def byteout(self):
        if self.b == 0xFF:
            if self.bp >= 0:
                self.emit()
            self.b = (self.c >> 20) & 0xFF
            self.bp += 1
            self.c &= 0xFFFFF
            self.ct = 7
            return
        if self.c < 0x8000000:
            if self.bp >= 0:
                self.emit()
            self.b = (self.c >> 19) & 0xFF
            self.bp += 1
            self.c &= 0x7FFFF
            self.ct = 8
            return
        self.b += 1
        if self.b != 0xFF:
            if self.bp >= 0:
                self.emit()
            self.b = (self.c >> 19) & 0xFF
            self.bp += 1
            self.c &= 0x7FFFF
            self.ct = 8
            return
        self.c &= 0x7FFFFFF
        if self.bp >= 0:
            self.emit()
        self.b = (self.c >> 20) & 0xFF
        self.bp += 1
        self.c &= 0xFFFFF
        self.ct = 7

    def encode(self, ctxnum, d):
        i = self.context[ctxnum]
        mps = 1 if i > 46 else 0
        qe = Q92[i]
        if d != mps:
            self.a -= qe
            if self.a < qe:
                self.c = (self.c + qe) & 0xFFFFFFFF
            else:
                self.a = qe
            self.context[ctxnum] = LPS_TARGET[i]
        else:
            self.a -= qe
            if (self.a & 0x8000) == 0:
                if self.a < qe:
                    self.a = qe
                else:
                    self.c = (self.c + qe) & 0xFFFFFFFF
                self.context[ctxnum] = MPS_TARGET[i]
            else:
                self.c = (self.c + qe) & 0xFFFFFFFF
                return
        while True:
            self.a <<= 1
            self.c = (self.c << 1) & 0xFFFFFFFF
            self.ct -= 1
            if self.ct == 0:
                self.byteout()
            if (self.a & 0x8000) != 0:
                break

    def finalize(self):
        tempc = self.c + self.a
        self.c |= 0xFFFF
        if self.c >= tempc:
            self.c -= 0x8000
        self.c = (self.c << self.ct) & 0xFFFFFFFF
        self.byteout()
        self.c = (self.c << self.ct) & 0xFFFFFFFF
        self.byteout()
        self.emit()
        if self.b != 0xFF:
            self.b = 0xFF
            self.emit()
        self.b = 0xAC
        self.emit()
        return bytes(self.out)
def getp(img, stride, w, h, x, y):
    if x < 0 or x >= w or y < 0 or y >= h:
        return 0
    return (img[y * stride + (x >> 3)] >> (7 - (x & 7))) & 1

def encode_template0(img, w, h):
    stride = (w + 7) // 8
    mq = MQ()
    for y in range(h):
        out_byte = 0
        pd = 0
        ppd = 0
        if y >= 1:
            base = (y - 1) * stride
            pd = img[base] << 8
            if w > 8:
                pd |= img[base + 1]
        if y >= 2:
            base = (y - 2) * stride
            ppd = img[base] << 8
            if w > 8:
                ppd |= img[base + 1]
        for x in range(w):
            context = out_byte & 0x0F
            context |= getp(img, stride, w, h, x + 3, y - 1) << 4
            context |= (pd >> 8) & 0x3E0
            context |= getp(img, stride, w, h, x - 3, y - 1) << 10
            context |= getp(img, stride, w, h, x + 2, y - 2) << 11
            context |= (ppd >> 2) & 0x7000
            context |= getp(img, stride, w, h, x - 2, y - 2) << 15
            v = getp(img, stride, w, h, x, y)
            mq.encode(context, v)
            pd <<= 1
            ppd <<= 1
            out_byte = ((out_byte << 1) | v) & 0xFF
    return mq.finalize()

def encode_template(img, w, h, t):
    stride = (w + 7) // 8
    mq = MQ()
    gx, gy = 3, -1
    for y in range(h):
        out_byte = 0
        pd = 0
        ppd = 0
        if y >= 1:
            base = (y - 1) * stride
            pd = img[base] << 8
            if w > 8:
                pd |= img[base + 1]
        if t in (1, 2) and y >= 2:
            base = (y - 2) * stride
            ppd = img[base] << 8
            if w > 8:
                ppd |= img[base + 1]
        for x in range(w):
            at = getp(img, stride, w, h, x + gx, y + gy)
            if t == 1:
                ctx = (out_byte & 0x07) | (at << 3) | ((pd >> 9) & 0x1F0) | ((ppd >> 4) & 0x1E00)
            elif t == 2:
                ctx = (out_byte & 0x03) | (at << 2) | ((pd >> 11) & 0x078) | ((ppd >> 7) & 0x380)
            else:
                ctx = (out_byte & 0x0F) | (at << 4) | ((pd >> 9) & 0x3E0)
            v = getp(img, stride, w, h, x, y)
            mq.encode(ctx, v)
            pd <<= 1
            ppd <<= 1
            out_byte = ((out_byte << 1) | v) & 0xFF
    return mq.finalize()

def _seg(number, type_code, page, data):
    b = bytearray()
    b += number.to_bytes(4, "big")
    b.append(type_code & 0x3F)   # page-association-size bit 6 clear
    b.append(0x00)               # referred-to count 0 (short form)
    b.append(page)
    b += len(data).to_bytes(4, "big")
    b += data
    return bytes(b)

def build_stream(w, h, t, mq, tpgd=False):
    pageinfo = (w.to_bytes(4, "big") + h.to_bytes(4, "big") + (0).to_bytes(4, "big")
                + (0).to_bytes(4, "big") + bytes([0x00, 0x00, 0x00]))
    gen_flags = ((t << 1) | (0x08 if tpgd else 0)) & 0x3F
    region = (w.to_bytes(4, "big") + h.to_bytes(4, "big") + (0).to_bytes(4, "big")
              + (0).to_bytes(4, "big") + bytes([0x00, gen_flags, 0x03, 0xFF]) + mq)
    return _seg(0, 48, 1, pageinfo) + _seg(1, 38, 1, region) + _seg(2, 49, 1, (1).to_bytes(4, "big"))

# The typical-prediction pseudo-context is per template (T.88 6.2.5.7), not the same value for each.
LTP_CONTEXT = {1: 0x0795, 2: 0x00E5, 3: 0x0195}

def tpgd_bitmap(w=16, h=16):
    """A bitmap with duplicate adjacent rows, so the typical-prediction copy path is exercised."""
    stride = (w + 7) // 8
    bitmap = bytearray(stride * h)
    for y in range(4, 12):
        bitmap[y * stride:(y + 1) * stride] = bytes([0xF0, 0x0F])[:stride]
    return bytes(bitmap)

def encode_template_tpgd(img, w, h, t):
    stride = (w + 7) // 8
    mq = MQ()
    gx, gy = 3, -1
    ltp = 0
    for y in range(h):
        sltp = 0
        if y >= 1:
            if img[y * stride:(y + 1) * stride] == img[(y - 1) * stride:y * stride]:
                sltp = ltp ^ 1
                ltp = 1
            else:
                sltp = ltp
                ltp = 0
        mq.encode(LTP_CONTEXT[t], sltp)
        if ltp:
            continue
        out_byte = 0
        pd = 0
        ppd = 0
        if y >= 1:
            base = (y - 1) * stride
            pd = img[base] << 8
            if w > 8:
                pd |= img[base + 1]
        if t in (1, 2) and y >= 2:
            base = (y - 2) * stride
            ppd = img[base] << 8
            if w > 8:
                ppd |= img[base + 1]
        for x in range(w):
            at = getp(img, stride, w, h, x + gx, y + gy)
            if t == 1:
                ctx = (out_byte & 0x07) | (at << 3) | ((pd >> 9) & 0x1F0) | ((ppd >> 4) & 0x1E00)
            elif t == 2:
                ctx = (out_byte & 0x03) | (at << 2) | ((pd >> 11) & 0x078) | ((ppd >> 7) & 0x380)
            else:
                ctx = (out_byte & 0x0F) | (at << 4) | ((pd >> 9) & 0x3E0)
            v = getp(img, stride, w, h, x, y)
            mq.encode(ctx, v)
            pd <<= 1
            ppd <<= 1
            out_byte = ((out_byte << 1) | v) & 0xFF
    return mq.finalize()

def main():
    here = Path(__file__).resolve().parents[2]
    assets = here / "tests" / "SharpCorePDF.Tests" / "Assets"
    output = Path(sys.argv[1]) if len(sys.argv) > 1 else assets / "jbig2"
    output.mkdir(parents=True, exist_ok=True)
    img = (assets / "ccitt" / "ccitt-expected.bin").read_bytes()

    if encode_template0(img, 16, 16) != bytes.fromhex("0216f3e7fc16bf9233c929afe848fe0b7ec3e9ffac"):
        raise SystemExit("the template-0 encoder no longer matches jbig2enc's own output; refusing to write")

    for template in (1, 2, 3):
        mq = encode_template(img, 16, 16, template)
        stream = build_stream(16, 16, template, mq)
        (output / f"jbig2-arith-t{template}.jb2").write_bytes(stream)
        (output / f"jbig2-arith-t{template}.jb2.expected.bin").write_bytes(img)
        print(f"wrote jbig2-arith-t{template}.jb2 ({len(stream)} bytes)")

    repeated = tpgd_bitmap()

    for template in (1, 2, 3):
        mq = encode_template_tpgd(repeated, 16, 16, template)
        stream = build_stream(16, 16, template, mq, tpgd=True)
        (output / f"jbig2-arith-t{template}-tpgd.jb2").write_bytes(stream)
        (output / f"jbig2-arith-t{template}-tpgd.jb2.expected.bin").write_bytes(repeated)
        print(f"wrote jbig2-arith-t{template}-tpgd.jb2 ({len(stream)} bytes)")


if __name__ == "__main__":
    main()



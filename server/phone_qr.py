"""QR Model 2, version 5-L, byte mode, mask 0. Short local URLs only."""
import struct
import zlib

SIDE = 37
DATA_WORDS = 108
CHECK_WORDS = 26


def product(a, b):
    """Product in the QR code's GF(256) field."""
    n = 0
    while b:
        if b & 1:
            n ^= a
        a = ((a << 1) ^ (0x11d if a & 0x80 else 0)) & 0xff
        b >>= 1
    return n


def codewords(url):
    payload = url.encode('ascii')
    if not 1 <= len(payload) <= 106:
        raise ValueError('AR URL exceeds QR version 5-L byte capacity')
    bits = '0100' + f'{len(payload):08b}' + ''.join(f'{x:08b}' for x in payload) + '0000'
    data = [int(bits[i:i+8],2) for i in range(0,len(bits),8)]
    data.extend((0xec,0x11)[i % 2] for i in range(DATA_WORDS-len(data)))
    # One Reed-Solomon block with 26 correction symbols.
    divisor = [1]
    power = 1
    for _ in range(CHECK_WORDS):
        poly = [0] * (len(divisor)+1)
        for i, v in enumerate(divisor):
            poly[i] ^= v
            poly[i+1] ^= product(v,power)
        divisor = poly
        power = product(power,2)
    message = data + [0] * CHECK_WORDS
    for i in range(DATA_WORDS):
        leading = message[i]
        if leading:
            for j, coefficient in enumerate(divisor):
                message[i+j] ^= product(leading,coefficient)
    return data + message[-CHECK_WORDS:]


def matrix(url):
    words = codewords(url)
    cells = [[None] * SIDE for _ in range(SIDE)]
    for i in range(SIDE):
        cells[i][6] = cells[6][i] = (i % 2 == 0)
    def square(cx, cy, radius, rings):
        for y in range(max(0,cy-radius),min(SIDE,cy+radius+1)):
            for x in range(max(0,cx-radius),min(SIDE,cx+radius+1)):
                cells[y][x] = max(abs(y-cy),abs(x-cx)) in rings

    for corner in ((3,3),(SIDE-4,3),(3,SIDE-4)):
        square(*corner,4,{0,1,3})
    square(SIDE-7,SIDE-7,2,{0,2})
    # Level L and mask 0 with BCH correction and fixed QR format mask.
    format_bits = 0x77c4
    left = ([(8,y) for y in range(6)] + [(8,7),(8,8),(7,8)]
            + [(x,8) for x in range(5,-1,-1)])
    right = ([(x,8) for x in range(SIDE-1,SIDE-9,-1)]
             + [(8,y) for y in range(SIDE-7,SIDE)])
    for copy in (left,right):
        for i,(x,y) in enumerate(copy):
            cells[y][x] = (format_bits >> i) & 1
    cells[SIDE-8][8] = 1
    i = 0
    col = SIDE-1
    up = True
    while col > 0:
        if col == 6:
            col -= 1
        for y in (range(SIDE-1,-1,-1) if up else range(SIDE)):
            for x in (col,col-1):
                if cells[y][x] is None:
                    bit = (words[i//8] >> (7 - i%8)) & 1 if i < len(words)*8 else 0
                    cells[y][x] = bit ^ ((x+y) % 2 == 0)
                    i += 1
        col -= 2
        up = not up
    return cells


def qr_png(url):
    scale, quiet = 8, 4
    cells = matrix(url)
    edge = (SIDE + quiet*2)*scale
    blank = b'\x00' + b'\xff'*edge
    rows = [blank]*(quiet*scale)
    for line in cells:
        colors = b''.join((b'\x00' if bit else b'\xff') * scale for bit in line)
        row = b'\x00' + b'\xff'*(quiet*scale) + colors + b'\xff'*(quiet*scale)
        rows.extend([row]*scale)
    rows.extend([blank]*(quiet*scale))
    def chunk(kind, data):
        return struct.pack('>I',len(data)) + kind + data + struct.pack('>I',zlib.crc32(kind+data))
    header = struct.pack('>IIBBBBB',edge,edge,8,0,0,0,0)
    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR',header)
            + chunk(b'IDAT',zlib.compress(b''.join(rows), 6)) + chunk(b'IEND',b''))

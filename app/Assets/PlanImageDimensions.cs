using System.IO;

// Read dimensions before giving native texture decoders compressed user input.
internal static class PlanImageDimensions
{
    const int MaxSide = 8192;
    const int MaxPixels = 16000000;
    public static void Validate(byte[] data)
    {
        int length = data.Length;
        if (length >= 24 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4e && data[3] == 0x47 &&
            data[4] == 13 && data[5] == 10 && data[6] == 26 && data[7] == 10 &&
            data[12] == 'I' && data[13] == 'H' && data[14] == 'D' && data[15] == 'R') {
            Check(Read32(data,16), Read32(data,20)); return;
        }
        if (length >= 4 && data[0] == 0xff && data[1] == 0xd8) {
            int i = 2;
            while (i + 3 < length && data[i++] == 0xff) {
                while (i < length && data[i] == 0xff) i++;
                if (i + 2 >= length) break;
                int marker = data[i++];
                if (marker == 0xd9 || marker == 0xda) break;
                if (marker == 0x01 || (marker >= 0xd0 && marker <= 0xd7)) continue;
                int size = (data[i] << 8) | data[i+1];
                if (size < 2 || size > length-i) break;
                if (marker >= 0xc0 && marker <= 0xcf && marker != 0xc4 && marker != 0xc8 && marker != 0xcc) {
                    if (size < 8) break;
                    Check((data[i+5] << 8) | data[i+6], (data[i+3] << 8) | data[i+4]); return;
                }
                i += size;
            }
        }
        throw new InvalidDataException("PNG 또는 JPG 이미지를 선택해 주세요.");
    }

    static long Read32(byte[] bytes, int i) =>
        ((long)bytes[i] << 24) | ((long)bytes[i+1] << 16) | ((long)bytes[i+2] << 8) | bytes[i+3];

    static void Check(long width, long height)
    {
        if (width <= 0 || height <= 0 || width > MaxSide || height > MaxSide || width * height > MaxPixels)
            throw new InvalidDataException("한 변 8,192픽셀, 전체 1,600만 화소 이하의 도면을 선택해 주세요.");
    }
}

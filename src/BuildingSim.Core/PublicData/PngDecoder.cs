using System.IO.Compression;

namespace BuildingSim.Core.PublicData;

/// <summary>
/// 地図タイル (PNG) の画素を読むための最小限の PNG デコーダ。
/// 計算部は Windows 専用の System.Drawing に依存させないため自前で持つ。
/// 対応: 8bit のグレー / RGB / パレット (1,2,4,8bit) / グレー+α / RGBA。インターレースは非対応。
/// </summary>
public static class PngDecoder
{
    public sealed class Image
    {
        public int Width { get; init; }
        public int Height { get; init; }
        /// <summary>RGBA を 4 バイトずつ並べたもの。</summary>
        public required byte[] Rgba { get; init; }
        public (byte R, byte G, byte B, byte A) Pixel(int x, int y)
        {
            int k = (y * Width + x) * 4;
            return (Rgba[k], Rgba[k + 1], Rgba[k + 2], Rgba[k + 3]);
        }
    }

    public static Image Decode(byte[] png)
    {
        if (png.Length < 8 || png[0] != 0x89 || png[1] != (byte)'P') throw new InvalidDataException("PNG ではありません");
        int pos = 8, width = 0, height = 0, depth = 0, colorType = 0;
        byte[]? palette = null, trns = null;
        using var idat = new MemoryStream();
        while (pos + 8 <= png.Length)
        {
            int len = (png[pos] << 24) | (png[pos + 1] << 16) | (png[pos + 2] << 8) | png[pos + 3];
            string type = System.Text.Encoding.ASCII.GetString(png, pos + 4, 4);
            int data = pos + 8;
            switch (type)
            {
                case "IHDR":
                    width = BE(png, data); height = BE(png, data + 4); depth = png[data + 8]; colorType = png[data + 9];
                    if (png[data + 12] != 0) throw new NotSupportedException("インターレース PNG は非対応");
                    break;
                case "PLTE": palette = png.AsSpan(data, len).ToArray(); break;
                case "tRNS": trns = png.AsSpan(data, len).ToArray(); break;
                case "IDAT": idat.Write(png, data, len); break;
                case "IEND": pos = png.Length; continue;
            }
            pos = data + len + 4; // CRC は読み飛ばす
        }

        int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new NotSupportedException($"色形式 {colorType}") };
        if (colorType != 3 && depth != 8) throw new NotSupportedException($"ビット深度 {depth}");
        int bitsPerPixel = channels * depth;
        int stride = (width * bitsPerPixel + 7) / 8;
        int bpp = Math.Max(1, bitsPerPixel / 8);

        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        z.CopyTo(raw);
        var buf = raw.ToArray();

        var rgba = new byte[width * height * 4];
        var prev = new byte[stride];
        var cur = new byte[stride];
        for (int y = 0; y < height; y++)
        {
            int off = y * (stride + 1);
            byte filter = buf[off];
            Array.Copy(buf, off + 1, cur, 0, stride);
            Unfilter(filter, cur, prev, bpp);
            for (int x = 0; x < width; x++)
            {
                int o = (y * width + x) * 4;
                switch (colorType)
                {
                    case 0: rgba[o] = rgba[o + 1] = rgba[o + 2] = cur[x]; rgba[o + 3] = 255; break;
                    case 2: rgba[o] = cur[x * 3]; rgba[o + 1] = cur[x * 3 + 1]; rgba[o + 2] = cur[x * 3 + 2]; rgba[o + 3] = 255; break;
                    case 4: rgba[o] = rgba[o + 1] = rgba[o + 2] = cur[x * 2]; rgba[o + 3] = cur[x * 2 + 1]; break;
                    case 6: Array.Copy(cur, x * 4, rgba, o, 4); break;
                    case 3:
                        int bit = x * depth;
                        int idx = (cur[bit >> 3] >> (8 - depth - (bit & 7))) & ((1 << depth) - 1);
                        rgba[o] = palette![idx * 3]; rgba[o + 1] = palette[idx * 3 + 1]; rgba[o + 2] = palette[idx * 3 + 2];
                        rgba[o + 3] = trns != null && idx < trns.Length ? trns[idx] : (byte)255;
                        break;
                }
            }
            (prev, cur) = (cur, prev);
        }
        return new Image { Width = width, Height = height, Rgba = rgba };
    }

    static void Unfilter(byte filter, byte[] cur, byte[] prev, int bpp)
    {
        for (int i = 0; i < cur.Length; i++)
        {
            int a = i >= bpp ? cur[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
            cur[i] = filter switch
            {
                1 => (byte)(cur[i] + a),
                2 => (byte)(cur[i] + b),
                3 => (byte)(cur[i] + ((a + b) >> 1)),
                4 => (byte)(cur[i] + Paeth(a, b, c)),
                _ => cur[i],
            };
        }
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    static int BE(byte[] b, int i) => (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];
}

/// <summary>Web メルカトルの地図タイル座標。</summary>
public static class TileMath
{
    /// <summary>緯度経度 → ズーム z の全体ピクセル座標 (タイル 256px)。</summary>
    public static (double X, double Y) ToPixel(double lat, double lon, int z)
    {
        double n = Math.Pow(2, z) * 256;
        double x = (lon + 180) / 360 * n;
        double r = lat * Math.PI / 180;
        double y = (1 - Math.Log(Math.Tan(r) + 1 / Math.Cos(r)) / Math.PI) / 2 * n;
        return (x, y);
    }

    /// <summary>ズーム z で 1 ピクセルが何 m か。</summary>
    public static double MetersPerPixel(double lat, int z) => 156543.03392 * Math.Cos(lat * Math.PI / 180) / Math.Pow(2, z);
}

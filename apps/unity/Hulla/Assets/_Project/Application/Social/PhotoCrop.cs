using System;
using UnityEngine;

namespace Hulla.Application.Social
{
    /// <summary>
    /// Turns any picture into the photo the server takes (OQ-074): the centre square, resampled to
    /// <see cref="Size"/> pixels a side and saved as a JPEG. Runs on the CPU, so it works without a GPU and
    /// gives the same bytes on every phone.
    /// </summary>
    public static class PhotoCrop
    {
        /// <summary>Sharp on a seat at three times scale, and 10 to 25 KB as a JPEG.</summary>
        public const int Size = 256;

        public const int Quality = 80;

        /// <summary>The server refuses more than 48 KB; a busy picture is saved again at a lower quality.</summary>
        public const int MaxBytes = 48 * 1024;

        /// <summary>The centre square of <paramref name="source"/>, which must be readable.</summary>
        public static RectInt CentreSquare(int width, int height)
        {
            var side = Math.Min(width, height);
            return new RectInt((width - side) / 2, (height - side) / 2, side, side);
        }

        /// <summary>The centre square at <paramref name="size"/> pixels, bilinear (box-averaged when it shrinks a lot).</summary>
        public static Texture2D Square(Texture2D source, int size = Size)
        {
            var pixels = source.GetPixels32();
            var square = CentreSquare(source.width, source.height);
            var output = new Color32[size * size];
            var scale = (float)square.width / size;
            // Shrinking by more than two: average a small grid per pixel so detail does not shimmer.
            var taps = Math.Max(1, Math.Min(4, (int)Math.Floor(scale / 2f)));
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    float r = 0, g = 0, b = 0;
                    for (var ty = 0; ty < taps; ty++)
                    {
                        for (var tx = 0; tx < taps; tx++)
                        {
                            var sx = square.x + (x + (tx + 0.5f) / taps) * scale - 0.5f;
                            var sy = square.y + (y + (ty + 0.5f) / taps) * scale - 0.5f;
                            var c = Sample(pixels, source.width, source.height, sx, sy);
                            r += c.r;
                            g += c.g;
                            b += c.b;
                        }
                    }

                    var n = taps * taps;
                    output[y * size + x] = new Color32((byte)(r / n + 0.5f), (byte)(g / n + 0.5f), (byte)(b / n + 0.5f), 255);
                }
            }

            var texture = new Texture2D(size, size, TextureFormat.RGB24, false);
            texture.SetPixels32(output);
            texture.Apply(false, false);
            return texture;
        }

        /// <summary>The photo's JPEG, under <see cref="MaxBytes"/>.</summary>
        public static byte[] Jpeg(Texture2D source)
        {
            var square = Square(source);
            try
            {
                var quality = Quality;
                var bytes = square.EncodeToJPG(quality);
                while (bytes.Length > MaxBytes && quality > 40)
                {
                    quality -= 10;
                    bytes = square.EncodeToJPG(quality);
                }

                return bytes;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(square);
            }
        }

        private static Color Sample(Color32[] pixels, int width, int height, float x, float y)
        {
            x = Mathf.Clamp(x, 0, width - 1);
            y = Mathf.Clamp(y, 0, height - 1);
            var x0 = (int)x;
            var y0 = (int)y;
            var x1 = Math.Min(x0 + 1, width - 1);
            var y1 = Math.Min(y0 + 1, height - 1);
            var fx = x - x0;
            var fy = y - y0;
            Color a = pixels[y0 * width + x0];
            Color b = pixels[y0 * width + x1];
            Color c = pixels[y1 * width + x0];
            Color d = pixels[y1 * width + x1];
            return Color.Lerp(Color.Lerp(a, b, fx), Color.Lerp(c, d, fx), fy) * 255f;
        }
    }
}

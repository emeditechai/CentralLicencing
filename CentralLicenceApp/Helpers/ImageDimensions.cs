using System;
using System.IO;

namespace CentralLicenceApp.Helpers
{
    /// <summary>Reads width/height from PNG or JPEG headers (no image library needed).</summary>
    public static class ImageDimensions
    {
        public static (int Width, int Height)? Read(string path)
        {
            try
            {
                using var fs = File.OpenRead(path);
                using var br = new BinaryReader(fs);
                var sig = br.ReadBytes(8);
                if (sig.Length >= 8 && sig[0] == 0x89 && sig[1] == 0x50 && sig[2] == 0x4E && sig[3] == 0x47)
                {
                    br.ReadBytes(8);                                  // IHDR length + type
                    return (ReadBE32(br), ReadBE32(br));
                }
                if (sig.Length >= 2 && sig[0] == 0xFF && sig[1] == 0xD8)
                {
                    fs.Position = 2;
                    while (fs.Position < fs.Length)
                    {
                        if (br.ReadByte() != 0xFF) continue;
                        var marker = br.ReadByte();
                        while (marker == 0xFF) marker = br.ReadByte();
                        if (marker is 0xD8 or 0x01 || (marker >= 0xD0 && marker <= 0xD7)) continue;
                        var len = ReadBE16(br);
                        // SOF0..SOF15 except DHT(C4), JPG(C8), DAC(CC) carry the frame size
                        if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                        {
                            br.ReadByte();                            // precision
                            var h = ReadBE16(br);
                            var w = ReadBE16(br);
                            return (w, h);
                        }
                        fs.Position += len - 2;
                    }
                }
            }
            catch (IOException) { }
            return null;
        }

        private static int ReadBE16(BinaryReader br) { var b = br.ReadBytes(2); return (b[0] << 8) | b[1]; }
        private static int ReadBE32(BinaryReader br) { var b = br.ReadBytes(4); return (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3]; }
    }
}

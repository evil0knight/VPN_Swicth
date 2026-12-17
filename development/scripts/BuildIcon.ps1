[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Source, [Parameter(Mandatory=$true)][string]$Destination)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
if (-not ('VpnDeskBuild.IconWriter' -as [type])) {
    Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace VpnDeskBuild {
    public static class IconWriter {
        public static void Create(string source, string destination) {
            int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
            var images = new byte[sizes.Length][];
            using (var original = Image.FromFile(source)) {
                if (original.Width != original.Height || original.Width < 256)
                    throw new InvalidDataException("VpnDesk.png must be square and at least 256 x 256 pixels.");
                for (int i = 0; i < sizes.Length; i++) {
                    int size = sizes[i];
                    using (var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb))
                    using (var graphics = Graphics.FromImage(bitmap)) {
                        graphics.CompositingMode = CompositingMode.SourceCopy;
                        graphics.CompositingQuality = CompositingQuality.HighQuality;
                        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        graphics.DrawImage(original, new Rectangle(0, 0, size, size));
                        // Standard 32-bit ICO DIB plus an alpha-compatible transparency mask.
                        using (var memory = new MemoryStream())
                        using (var writer = new BinaryWriter(memory)) {
                            int maskStride = ((size + 31) / 32) * 4;
                            writer.Write(40); writer.Write(size); writer.Write(size * 2);
                            writer.Write((ushort)1); writer.Write((ushort)32);
                            writer.Write(0); writer.Write(size * size * 4 + maskStride * size);
                            writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0);
                            for (int y = size - 1; y >= 0; y--)
                                for (int x = 0; x < size; x++) {
                                    var pixel = bitmap.GetPixel(x, y);
                                    writer.Write(pixel.B); writer.Write(pixel.G); writer.Write(pixel.R); writer.Write(pixel.A);
                                }
                            for (int y = size - 1; y >= 0; y--) {
                                var mask = new byte[maskStride];
                                for (int x = 0; x < size; x++)
                                    if (bitmap.GetPixel(x, y).A == 0) mask[x / 8] |= (byte)(0x80 >> (x % 8));
                                writer.Write(mask);
                            }
                            images[i] = memory.ToArray();
                        }
                    }
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination)));
            using (var stream = File.Create(destination))
            using (var writer = new BinaryWriter(stream)) {
                writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)sizes.Length);
                int offset = 6 + sizes.Length * 16;
                for (int i = 0; i < sizes.Length; i++) {
                    writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
                    writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
                    writer.Write((byte)0); writer.Write((byte)0);
                    writer.Write((ushort)1); writer.Write((ushort)32);
                    writer.Write(images[i].Length); writer.Write(offset); offset += images[i].Length;
                }
                foreach (var image in images) writer.Write(image);
            }
        }
    }
}
'@
}
[VpnDeskBuild.IconWriter]::Create([IO.Path]::GetFullPath($Source), [IO.Path]::GetFullPath($Destination))

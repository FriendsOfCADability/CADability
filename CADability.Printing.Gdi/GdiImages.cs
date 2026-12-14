using CADability.GeoObject;
using CADability.Shapes;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CADability.Printing.Gdi
{
    /// <summary>
    /// Conversions between CADability's <see cref="RasterImage"/> and GDI+ images, and the image operations that need GDI+.
    /// Up to version 1.x the kernel used GDI+ bitmaps itself; since 2.0 it keeps the encoded image file, and GDI+ paint
    /// interfaces decode it here (those of CADability.Forms do).
    /// </summary>
    public static class GdiImages
    {
        // the decoded bitmap of each image, as long as the image lives; null for an image GDI+ cannot decode
        private static readonly ConditionalWeakTable<RasterImage, Bitmap> decoded = new ConditionalWeakTable<RasterImage, Bitmap>();

        /// <summary>
        /// The GDI+ bitmap of <paramref name="image"/>. It is decoded once and shared by all callers as long as the image
        /// lives, so it must neither be changed nor disposed.
        /// </summary>
        /// <param name="image">The image, may be null</param>
        /// <returns>The bitmap, null for null or an image GDI+ cannot decode</returns>
        public static Bitmap ToGdiBitmap(this RasterImage image)
        {
            if (image == null) return null;
            return decoded.GetValue(image, Decode);
        }
        private static Bitmap Decode(RasterImage image)
        {
            try
            {
                return DecodeCopy(image);
            }
            catch (Exception e) when (e is ArgumentException || e is ExternalException)
            {
                return null;
            }
        }
        /// <summary>
        /// A new bitmap of the image, which the caller owns.
        /// </summary>
        private static Bitmap DecodeCopy(RasterImage image)
        {
            using (Stream stream = image.OpenRead())
            using (Bitmap fromStream = new Bitmap(stream))
            {
                // GDI+ needs the stream as long as a bitmap made from a stream lives; the copy does not
                return new Bitmap(fromStream);
            }
        }
        /// <summary>
        /// Encodes a GDI+ image as a <see cref="RasterImage"/>: PNG, JPEG, GIF and BMP images keep their format, everything
        /// else (e.g. a bitmap created in memory, TIFF or a metafile) becomes PNG.
        /// </summary>
        /// <param name="image">The image, may be null</param>
        /// <returns>The image, null for null</returns>
        public static RasterImage ToRasterImage(this Image image)
        {
            if (image == null) return null;
            return new RasterImage(Encode(image));
        }
        /// <summary>
        /// A <see cref="RasterImage"/> of <paramref name="bitmap"/>, which <see cref="ToGdiBitmap"/> answers with
        /// <paramref name="bitmap"/> itself instead of a decoded copy. For icons a user interface hands out with
        /// <see cref="CADability.UserInterface.IUIService.GetBitmap"/>: keep the returned image and return it again for the
        /// same name. The bitmap must not be changed or disposed as long as the image is used.
        /// </summary>
        /// <param name="bitmap">The bitmap, may be null</param>
        /// <returns>The image, null for null</returns>
        public static RasterImage Share(Bitmap bitmap)
        {
            if (bitmap == null) return null;
            RasterImage res = new RasterImage(Encode(bitmap));
            decoded.Add(res, bitmap); // a new image, it cannot be in the table yet
            return res;
        }
        /// <summary>
        /// The bytes of an image file of <paramref name="image"/>: PNG, JPEG, GIF and BMP images keep their format,
        /// everything else becomes PNG. These bytes can be set as <see cref="Picture.ImageData"/> or
        /// <see cref="GeoObject.Icon.ImageData"/>.
        /// </summary>
        /// <param name="image">The image to encode</param>
        /// <returns>The bytes of the image file</returns>
        public static byte[] Encode(Image image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            ImageFormat format = image.RawFormat;
            if (!format.Equals(ImageFormat.Png) && !format.Equals(ImageFormat.Jpeg) && !format.Equals(ImageFormat.Gif) && !format.Equals(ImageFormat.Bmp))
                format = ImageFormat.Png;
            using (MemoryStream stream = new MemoryStream())
            {
                image.Save(stream, format);
                return stream.ToArray();
            }
        }
        /// <summary>
        /// The bytes of an image file in any format GDI+ can read (e.g. TIFF), converted to PNG unless it is a PNG, JPEG, GIF
        /// or BMP file. The kernel itself only reads these four formats (<see cref="Picture.ImageData"/>).
        /// </summary>
        /// <param name="path">The path of the image file</param>
        /// <returns>The bytes of the image file</returns>
        /// <exception cref="ArgumentException">The file is not an image GDI+ can read</exception>
        public static byte[] ReadImageFile(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            try
            {
                return new RasterImage(data).GetData();
            }
            catch (ArgumentException)
            {   // not one of the formats of the kernel
            }
            using (MemoryStream stream = new MemoryStream(data))
            using (Bitmap bitmap = new Bitmap(stream))
            {
                return Encode(bitmap);
            }
        }
        /// <summary>
        /// Clips the image of <paramref name="picture"/> with a shape: the pixels outside of the shape become transparent,
        /// the original pixels are lost (undo restores them). The clipped image is stored as PNG.
        /// </summary>
        /// <param name="picture">The picture to clip</param>
        /// <param name="plane">The plane as a reference system for the shape</param>
        /// <param name="shape">The shape for the clip operation</param>
        public static void Clip(this Picture picture, Plane plane, CompoundShape shape)
        {
            if (picture.ImageData == null) return;
            using (Bitmap bitmap = DecodeCopy(new RasterImage(picture.ImageData)))
            {
                Plane pln = new Plane(picture.Location, picture.DirectionWidth, picture.DirectionHeight);
                CompoundShape prsh = shape.Project(plane, pln);
                prsh = prsh.GetModified(ModOp2D.Scale(bitmap.Width / picture.DirectionWidth.Length, -bitmap.Height / picture.DirectionHeight.Length));
                prsh = prsh.GetModified(ModOp2D.Translate(0, bitmap.Height));
                using (GraphicsPath gp = prsh.CreateGraphicsPath())
                using (Region rg = new Region(gp))
                using (Bitmap clone = (Bitmap)bitmap.Clone())
                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    graphics.Clear(Color.FromArgb(0, 0, 0, 0));
                    graphics.SetClip(rg, CombineMode.Replace);
                    graphics.DrawImage(clone, new System.Drawing.Point(0, 0));
                }
                using (MemoryStream stream = new MemoryStream())
                {
                    bitmap.Save(stream, ImageFormat.Png);
                    picture.ImageData = stream.ToArray();
                }
            }
        }
    }
}

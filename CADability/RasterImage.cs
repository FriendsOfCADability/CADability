using System;
using System.IO;

namespace CADability
{
    /// <summary>
    /// An image to paint with <see cref="IPaintTo3D"/>, e.g. the image of a <see cref="GeoObject.Picture"/>, an
    /// <see cref="GeoObject.Icon"/> or a hot spot icon of an action. It is kept as the bytes of a PNG, JPEG, GIF or BMP
    /// file together with its size in pixels. The kernel never decodes the pixels; that is the job of the
    /// <see cref="IPaintTo3D"/> implementation, which may cache the decoded image per instance: an instance is
    /// immutable, and the same image should always be passed as the same instance.
    /// </summary>
    public sealed class RasterImage
    {
        private readonly byte[] data;

        /// <summary>
        /// Creates an image from the bytes of a PNG, JPEG, GIF or BMP file. The bytes are copied.
        /// </summary>
        /// <param name="data">The bytes of the image file</param>
        /// <exception cref="ArgumentNullException"><paramref name="data"/> is null</exception>
        /// <exception cref="ArgumentException">The data is not a PNG, JPEG, GIF or BMP file whose size can be read</exception>
        public RasterImage(byte[] data) : this((byte[])(data ?? throw new ArgumentNullException(nameof(data))).Clone(), true)
        {
        }
        private RasterImage(byte[] data, bool owned)
        {
            if (!EncodedImage.TryGetSize(data, out int width, out int height))
                throw new ArgumentException("The data is not a PNG, JPEG, GIF or BMP file.", nameof(data));
            this.data = data;
            Width = width;
            Height = height;
            Format = EncodedImage.FormatOf(data);
        }
        /// <summary>
        /// An image of bytes that nobody else changes, without copying them.
        /// </summary>
        internal static RasterImage Wrap(byte[] data)
        {
            return new RasterImage(data, true);
        }
        /// <summary>
        /// Reads an image from a PNG, JPEG, GIF or BMP file.
        /// </summary>
        /// <param name="path">The path of the file</param>
        /// <exception cref="ArgumentException">The file is not a PNG, JPEG, GIF or BMP file</exception>
        public static RasterImage FromFile(string path)
        {
            return Wrap(File.ReadAllBytes(path));
        }
        /// <summary>
        /// The width of the image in pixels.
        /// </summary>
        public int Width { get; }
        /// <summary>
        /// The height of the image in pixels.
        /// </summary>
        public int Height { get; }
        /// <summary>
        /// The format of the image file: "png", "jpeg", "gif" or "bmp".
        /// </summary>
        public string Format { get; }
        /// <summary>
        /// Returns a copy of the bytes of the image file.
        /// </summary>
        public byte[] GetData()
        {
            return (byte[])data.Clone();
        }
        /// <summary>
        /// Returns a read only stream on the bytes of the image file, e.g. to decode the image.
        /// </summary>
        public Stream OpenRead()
        {
            return new MemoryStream(data, false);
        }
    }
}

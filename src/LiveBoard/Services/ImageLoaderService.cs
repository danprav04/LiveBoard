using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiveBoard.Models;

namespace LiveBoard.Services;

public sealed class ImageLoaderService
{
    private const int WinCodecErrComponentNotFound = unchecked((int)0x88982F50);
    private const int WinCodecErrUnsupportedOperation = unchecked((int)0x88982F81);
    private static readonly int[] RetryDelaysMs = { 60, 100, 140, 180, 220, 250 };

    public async Task<LoadedImageResult> LoadFullImageAsync(
        string filePath,
        CancellationToken cancellationToken,
        int maxWaitMs = 3000)
    {
        var sw = Stopwatch.StartNew();
        int attempt = 0;
        string? lastError = null;
        long lastFileSize = 0;
        DateTime lastWriteUtc = DateTime.MinValue;
        string extension = Path.GetExtension(filePath);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            bool isFinalAttempt = sw.ElapsedMilliseconds >= maxWaitMs;
            try
            {
                var (bytes, length, writeUtc) = ReadAllBytesShared(filePath);
                lastFileSize = length;
                lastWriteUtc = writeUtc;

                if (bytes.Length == 0)
                {
                    lastError = "File is empty.";
                }
                else if (!isFinalAttempt && !IsLikelyCompleteImage(bytes, extension))
                {
                    lastError = "Image file is still writing.";
                }
                else
                {
                    BitmapSource bitmap = DecodeBitmapFromBytes(bytes, extension, decodeHeight: 0, decodeWidth: 0);
                    return new LoadedImageResult(
                        Image: bitmap,
                        PixelWidth: bitmap.PixelWidth,
                        PixelHeight: bitmap.PixelHeight,
                        FileSize: length,
                        LastWriteTimeUtc: writeUtc);
                }
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return new LoadedImageResult(
                    Image: null,
                    PixelWidth: 0,
                    PixelHeight: 0,
                    FileSize: 0,
                    LastWriteTimeUtc: DateTime.MinValue,
                    ErrorMessage: "File was removed.",
                    FileDisappeared: true);
            }
            catch (Exception ex) when (IsMissingWebpCodecException(ex, extension))
            {
                return new LoadedImageResult(
                    Image: null,
                    PixelWidth: 0,
                    PixelHeight: 0,
                    FileSize: lastFileSize,
                    LastWriteTimeUtc: lastWriteUtc,
                    ErrorMessage: "WebP decoding isn't available on this PC. Install Microsoft's WebP Image Extension.",
                    IsCodecMissing: true);
            }
            catch (Exception ex) when (
                ex is IOException or
                UnauthorizedAccessException or
                NotSupportedException or
                FileFormatException or
                InvalidOperationException or
                COMException)
            {
                lastError = ex.Message;
            }

            if (isFinalAttempt)
            {
                return new LoadedImageResult(
                    Image: null,
                    PixelWidth: 0,
                    PixelHeight: 0,
                    FileSize: lastFileSize,
                    LastWriteTimeUtc: lastWriteUtc,
                    ErrorMessage: lastError ?? "Unable to decode image.");
            }

            int delay = RetryDelaysMs[Math.Min(attempt, RetryDelaysMs.Length - 1)];
            attempt++;
            long remaining = maxWaitMs - sw.ElapsedMilliseconds;
            int waitMs = (int)Math.Clamp(delay, 25, Math.Max(25, remaining));
            await Task.Delay(waitMs, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<BitmapSource?> LoadThumbnailAsync(
        string filePath,
        int targetHeight,
        int maxWidth,
        CancellationToken cancellationToken)
    {
        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            string extension = Path.GetExtension(filePath);
            var (bytes, _, _) = ReadAllBytesShared(filePath);
            if (bytes.Length == 0 || !IsLikelyCompleteImage(bytes, extension))
            {
                return null;
            }

            return DecodeBitmapFromBytes(bytes, extension, decodeHeight: targetHeight, decodeWidth: maxWidth);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads all bytes using FileShare.ReadWrite | FileShare.Delete and closes the handle immediately
    /// so LiveBoard never locks files on disk.
    /// </summary>
    public static (byte[] Bytes, long Length, DateTime LastWriteTimeUtc) ReadAllBytesShared(string filePath)
    {
        using var fs = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 65536,
            options: FileOptions.SequentialScan);

        long length = fs.Length;
        DateTime writeUtc = File.GetLastWriteTimeUtc(filePath);
        if (length == 0)
        {
            return (Array.Empty<byte>(), 0, writeUtc);
        }

        if (length > int.MaxValue)
        {
            throw new IOException("Image file exceeds supported size.");
        }

        using var ms = new MemoryStream((int)length);
        fs.CopyTo(ms);
        return (ms.ToArray(), ms.Length, writeUtc);
    }

    internal static bool IsLikelyCompleteImage(byte[] bytes, string extension)
    {
        if (bytes.Length < 12)
        {
            return false;
        }

        if (extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            // PNG signature: 89 50 4E 47 0D 0A 1A 0A
            if (bytes.Length < 24 ||
                bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47 ||
                bytes[4] != 0x0D || bytes[5] != 0x0A || bytes[6] != 0x1A || bytes[7] != 0x0A)
            {
                return false;
            }

            ReadOnlySpan<byte> iend = stackalloc byte[] { 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 };
            int start = Math.Max(0, bytes.Length - 64);
            return bytes.AsSpan(start).IndexOf(iend) >= 0;
        }

        if (extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
        {
            // JPEG SOI: FF D8, EOI: FF D9
            if (bytes[0] != 0xFF || bytes[1] != 0xD8)
            {
                return false;
            }

            int start = Math.Max(2, bytes.Length - 128);
            for (int i = bytes.Length - 2; i >= start; i--)
            {
                if (bytes[i] == 0xFF && bytes[i + 1] == 0xD9)
                {
                    return true;
                }
            }

            return false;
        }

        if (extension.Equals(".webp", StringComparison.OrdinalIgnoreCase))
        {
            // RIFF <uint32 LE size> WEBP
            if (bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F' ||
                bytes[8] != 'W' || bytes[9] != 'E' || bytes[10] != 'B' || bytes[11] != 'P')
            {
                return false;
            }

            uint riffSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4, 4));
            return riffSize >= 4 && bytes.LongLength >= (long)riffSize + 8;
        }

        return true;
    }

    private static bool IsMissingWebpCodecException(Exception ex, string extension)
    {
        if (!extension.Equals(".webp", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (ex is COMException com &&
            (com.HResult == WinCodecErrComponentNotFound || com.HResult == WinCodecErrUnsupportedOperation))
        {
            return true;
        }

        return ex is NotSupportedException;
    }

    private static BitmapSource DecodeBitmapFromBytes(byte[] bytes, string extension, int decodeHeight, int decodeWidth)
    {
        int orientation = 1;
        int rawWidth = 0;
        int rawHeight = 0;

        bool isJpeg = extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                      extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);

        if (isJpeg || decodeHeight > 0)
        {
            try
            {
                using var probeStream = new MemoryStream(bytes, writable: false);
                var frame = BitmapFrame.Create(
                    probeStream,
                    BitmapCreateOptions.DelayCreation | BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.None);
                rawWidth = frame.PixelWidth;
                rawHeight = frame.PixelHeight;

                if (isJpeg && frame.Metadata is BitmapMetadata metadata &&
                    metadata.ContainsQuery("/app1/ifd/{ushort=274}"))
                {
                    object? val = metadata.GetQuery("/app1/ifd/{ushort=274}");
                    if (val is ushort u) orientation = u;
                    else if (val is short s) orientation = s;
                    else if (val is int i) orientation = i;
                }
            }
            catch
            {
                // Orientation/dimension probing is best-effort; continue with standard decode.
            }
        }

        int targetDecodeWidth = 0;
        int targetDecodeHeight = 0;
        if (decodeHeight > 0 && decodeWidth > 0)
        {
            if (rawWidth > 0 && rawHeight > 0)
            {
                double aspect = (double)rawWidth / rawHeight;
                if (aspect * decodeHeight > decodeWidth)
                {
                    targetDecodeWidth = Math.Min(decodeWidth, rawWidth);
                }
                else
                {
                    targetDecodeHeight = Math.Min(decodeHeight, rawHeight);
                }
            }
            else
            {
                targetDecodeHeight = decodeHeight;
            }
        }

        BitmapSource decoded;
        try
        {
            decoded = DecodeWithBitmapImage(bytes, targetDecodeWidth, targetDecodeHeight, ignoreColorProfile: false);
        }
        catch (Exception ex) when (ex is ArgumentException or FileFormatException or COMException or InvalidOperationException)
        {
            decoded = DecodeWithBitmapImage(bytes, targetDecodeWidth, targetDecodeHeight, ignoreColorProfile: true);
        }

        if (orientation is >= 2 and <= 8)
        {
            return ApplyExifOrientation(decoded, orientation);
        }

        return decoded;
    }

    private static BitmapImage DecodeWithBitmapImage(byte[] bytes, int decodeWidth, int decodeHeight, bool ignoreColorProfile)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.CreateOptions = ignoreColorProfile ? BitmapCreateOptions.IgnoreColorProfile : BitmapCreateOptions.None;
        if (decodeWidth > 0)
        {
            bi.DecodePixelWidth = decodeWidth;
        }
        else if (decodeHeight > 0)
        {
            bi.DecodePixelHeight = decodeHeight;
        }

        bi.StreamSource = ms;
        bi.EndInit();
        bi.Freeze();
        return bi;
    }

    private static BitmapSource ApplyExifOrientation(BitmapSource source, int orientation)
    {
        Transform? transform = orientation switch
        {
            2 => new ScaleTransform(-1, 1),
            3 => new RotateTransform(180),
            4 => new ScaleTransform(1, -1),
            5 => CreateGroup(new RotateTransform(90), new ScaleTransform(-1, 1)),
            6 => new RotateTransform(90),
            7 => CreateGroup(new RotateTransform(270), new ScaleTransform(-1, 1)),
            8 => new RotateTransform(270),
            _ => null
        };

        if (transform is null)
        {
            return source;
        }

        var transformed = new TransformedBitmap();
        transformed.BeginInit();
        transformed.Source = source;
        transformed.Transform = transform;
        transformed.EndInit();
        transformed.Freeze();
        return transformed;
    }

    private static TransformGroup CreateGroup(params Transform[] transforms)
    {
        var group = new TransformGroup();
        foreach (var t in transforms)
        {
            group.Children.Add(t);
        }

        return group;
    }
}

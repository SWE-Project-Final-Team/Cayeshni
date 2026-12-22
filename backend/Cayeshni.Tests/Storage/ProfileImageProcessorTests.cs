using Cayeshni.Application.Common.Exceptions;
using Cayeshni.Infrastructure.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace Cayeshni.Tests.Storage;

public class ProfileImageProcessorTests
{
    private readonly ProfileImageProcessor _processor = new();

    [Fact]
    public async Task Photo_BecomesASquare_WithoutItsHiddenDetails()
    {
        using var photo = new Image<Rgb24>(600, 400);
        var details = new ExifProfile();
        details.SetValue(ExifTag.GPSLatitudeRef, "N");
        photo.Metadata.ExifProfile = details;
        using var input = new MemoryStream();
        await photo.SaveAsJpegAsync(input);
        input.Position = 0;

        await using var output = await _processor.ProcessAsync(input);
        using var result = await Image.LoadAsync(output);

        Assert.Equal((256, 256), (result.Width, result.Height));
        Assert.Equal("image/webp", result.Metadata.DecodedImageFormat!.DefaultMimeType);
        Assert.Null(result.Metadata.ExifProfile);
    }

    [Fact]
    public async Task HugePicture_IsRefused()
    {
        // A valid small PNG whose header is changed to 20000 x 20000.
        using var small = new Image<L8>(1, 1);
        using var input = new MemoryStream();
        await small.SaveAsPngAsync(input);
        var bytes = input.ToArray();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), 20_000);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), 20_000);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(
            bytes.AsSpan(29), Crc32(bytes.AsSpan(12, 17)));

        var ex = await Assert.ThrowsAsync<ValidationException>(() => _processor.ProcessAsync(new MemoryStream(bytes)));
        Assert.Contains("too large", ex.Message);
    }

    [Fact]
    public async Task OtherFormats_AreRefused_EvenWhenTheNameLooksRight()
    {
        using var picture = new Image<Rgb24>(10, 10);
        using var gif = new MemoryStream();
        await picture.SaveAsGifAsync(gif);
        using var tiff = new MemoryStream();
        await picture.SaveAsTiffAsync(tiff);

        foreach (var file in new[] { gif, tiff })
        {
            file.Position = 0;
            await Assert.ThrowsAsync<ValidationException>(() => _processor.ProcessAsync(file));
        }

        await Assert.ThrowsAsync<ValidationException>(() => _processor.ProcessAsync(new MemoryStream([1, 2, 3, 4])));
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }
}

using Cayeshni.Application.Common.Exceptions;
using Cayeshni.Application.Common.Interfaces;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;

namespace Cayeshni.Infrastructure.Services;

public class ProfileImageProcessor : IProfileImageProcessor
{
    // Enough for a 48 megapixel phone photo.
    private const long MaxPixels = 50_000_000;

    private static readonly DecoderOptions DecoderOptions = new()
    {
        // Only the formats we accept, whatever the file says it is.
        Configuration = new Configuration(
            new JpegConfigurationModule(),
            new PngConfigurationModule(),
            new WebpConfigurationModule()),
        MaxFrames = 1
    };

    public async Task<Stream> ProcessAsync(Stream stream)
    {
        try
        {
            // Read the size first. A small file can unpack into a huge picture.
            var info = await Image.IdentifyAsync(DecoderOptions, stream);
            if ((long)info.Width * info.Height > MaxPixels)
                throw new ValidationException("This picture is too large. Choose a smaller one.");

            stream.Position = 0;
            using var image = await Image.LoadAsync(DecoderOptions, stream);

            image.Mutate(x => x
                .AutoOrient() // must run before the metadata is dropped
                .Resize(new ResizeOptions
                {
                    Size = new Size(256, 256),
                    Mode = ResizeMode.Crop
                }));

            var output = new MemoryStream();
            await image.SaveAsync(output, new WebpEncoder
            {
                Quality = 80,
                SkipMetadata = true // photos can carry the place where they were taken
            });

            output.Position = 0;
            return output;
        }
        catch (ImageFormatException)
        {
            throw new ValidationException("We couldn't read this picture. Use a JPEG, PNG or WebP file.");
        }
    }
}

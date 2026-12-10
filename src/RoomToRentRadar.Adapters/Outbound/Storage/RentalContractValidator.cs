using System.IO.Compression;
using RoomToRentRadar.Application.UseCases.RentalConfirmations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Tokens;

namespace RoomToRentRadar.Adapters.Outbound.Storage;

internal static class RentalContractValidator
{
    public static string Validate(string mediaType, byte[] content, CancellationToken cancellationToken)
    {
        var normalized = mediaType.Trim().ToLowerInvariant();
        if (normalized is not ("image/jpeg" or "image/png" or "application/pdf"))
            throw new RentalConfirmationException(400, "unsupported_file_type", "contract");

        if (normalized == "application/pdf")
            ValidatePdf(content, cancellationToken);
        else
        {
            try
            {
                KycImageValidator.ValidateImageContent(content, normalized);
            }
            catch (InvalidOperationException)
            {
                throw new RentalConfirmationException(400, "unreadable_file", "contract");
            }
        }

        return normalized;
    }

    private static void ValidatePdf(byte[] content, CancellationToken cancellationToken)
    {
        try
        {
            if (!content.AsSpan().StartsWith("%PDF-"u8) ||
                !System.Text.Encoding.ASCII.GetString(content.AsSpan(Math.Max(0, content.Length - 64)))
                    .TrimEnd().EndsWith("%%EOF", StringComparison.Ordinal))
                throw new InvalidDataException();

            using var document = PdfDocument.Open(content, new ParsingOptions
            {
                UseLenientParsing = false,
                MaxStackDepth = 64,
                FilterProvider = new ContractPdfFilters(cancellationToken)
            });
            if (document.IsEncrypted || document.NumberOfPages is < 1 or > 100)
                throw new InvalidDataException();
            for (var page = 1; page <= document.NumberOfPages; page++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _ = document.GetPage(page);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
        {
            throw new RentalConfirmationException(400, "unreadable_file", "contract");
        }
    }

    private sealed class ContractPdfFilters(CancellationToken cancellationToken) : IFilterProvider
    {
        private static readonly IFilterProvider Defaults = DefaultFilterProvider.Instance;
        private readonly StrictFlateFilter _flate = new(cancellationToken);

        public IReadOnlyList<IFilter> GetFilters(DictionaryToken dictionary) =>
            UseStrictFlate(Defaults.GetFilters(dictionary));

        public IReadOnlyList<IFilter> GetNamedFilters(IReadOnlyList<NameToken> names) =>
            UseStrictFlate(Defaults.GetNamedFilters(names));

        public IReadOnlyList<IFilter> GetAllFilters() => UseStrictFlate(Defaults.GetAllFilters());

        private IFilter[] UseStrictFlate(IReadOnlyList<IFilter> filters) =>
            filters.Select(filter => filter is FlateFilter ? _flate : filter).ToArray();
    }

    private sealed class StrictFlateFilter(CancellationToken cancellationToken) : IFilter
    {
        private readonly FlateFilter _pdfFilter = new();
        private int _remainingDecodedBytes = 100 * 1024 * 1024;

        public bool IsSupported => true;

        public Memory<byte> Decode(
            Memory<byte> input, DictionaryToken streamDictionary, IFilterProvider filterProvider, int filterIndex)
        {
            // PdfPig can return the compressed input after a decoding error. Validate it with a
            // bounded zlib read before letting PdfPig apply any stream predictors.
            cancellationToken.ThrowIfCancellationRequested();
            if (input.Length < 6)
                throw new InvalidDataException("The PDF stream has an incomplete zlib envelope.");

            using var source = new MemoryStream(input.ToArray(), writable: false);
            using var decompressed = new ZLibStream(source, CompressionMode.Decompress);
            Span<byte> buffer = stackalloc byte[8192];
            int read;
            while ((read = decompressed.Read(buffer)) != 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _remainingDecodedBytes -= read;
                if (_remainingDecodedBytes < 0)
                    throw new InvalidDataException("The PDF exceeds the Flate decoding limit.");
            }

            var decoded = _pdfFilter.Decode(input, streamDictionary, filterProvider, filterIndex);
            if (decoded.Equals(input))
                throw new InvalidDataException("The PDF stream could not be decoded.");
            return decoded;
        }
    }
}

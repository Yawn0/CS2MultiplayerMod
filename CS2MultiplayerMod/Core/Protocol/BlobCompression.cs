using System;
using System.IO;
using System.IO.Compression;

namespace CS2MultiplayerMod.Core.Protocol
{
    /// <summary>
    /// GZip compression for the map blob on the join path. Only the host's .cok save
    /// is compressed (the join path), not periodic or other blobs. The client detects
    /// GZip magic (0x1F 0x8B) and decompresses transparently, so a future bump can be
    /// rolled back without breaking an already-compressed transfer.
    /// </summary>
    public static class BlobCompression
    {
        // GZip magic header
        private const byte GzipMagic0 = 0x1F;
        private const byte GzipMagic1 = 0x8B;

        // Do not compress tiny blobs - overhead exceeds benefit and wastes CPU.
        private const int MinCompressBytes = 4 * 1024;

        /// <summary>True if <paramref name="data"/> looks like GZip (header 0x1F 0x8B).</summary>
        public static bool IsCompressed(byte[] data)
        {
            return data != null && data.Length >= 2 && data[0] == GzipMagic0 && data[1] == GzipMagic1;
        }

        /// <summary>
        /// Compress <paramref name="raw"/> with GZip (Fastest). Returns original if compression
        /// would enlarge or if input is too small. Never returns null. Logs are caller's job.
        /// </summary>
        public static byte[] Compress(byte[] raw)
        {
            if (raw == null || raw.Length < MinCompressBytes) return raw;
            try
            {
                using (var output = new MemoryStream(raw.Length / 2))
                {
                    using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
                        gzip.Write(raw, 0, raw.Length);
                    byte[] compressed = output.ToArray();
                    // If compression enlarged (rare for already-compressed data), keep raw.
                    if (compressed.Length >= raw.Length) return raw;
                    return compressed;
                }
            }
            catch
            {
                // Compression must never take the host down - fall back to raw.
                return raw;
            }
        }

        /// <summary>
        /// Decompress if GZip magic, otherwise return as-is. Validates decompressed size.
        /// Throws <see cref="InvalidDataException"/> on corrupt GZip or oversize.
        /// </summary>
        public static byte[] Decompress(byte[] data, int maxDecompressedBytes)
        {
            if (data == null) return null;
            if (!IsCompressed(data)) return data;

            try
            {
                using (var input = new MemoryStream(data))
                using (var gzip = new GZipStream(input, CompressionMode.Decompress))
                using (var output = new MemoryStream(data.Length * 3))
                {
                    // Copy with cap to avoid zip-bomb.
                    var buffer = new byte[64 * 1024];
                    int total = 0;
                    int n;
                    while ((n = gzip.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        total += n;
                        if (total > maxDecompressedBytes)
                            throw new InvalidDataException("Decompressed size " + total + " exceeds cap " + maxDecompressedBytes);
                        output.Write(buffer, 0, n);
                    }

                    if (total == 0) throw new InvalidDataException("GZip decompressed to 0 bytes");
                    return output.ToArray();
                }
            }
            catch (InvalidDataException) { throw; }
            catch (Exception ex) { throw new InvalidDataException("GZip decompress failed: " + ex.Message, ex); }
        }
    }
}

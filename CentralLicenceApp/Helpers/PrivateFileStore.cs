using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace CentralLicenceApp.Helpers
{
    /// <summary>
    /// Keeps uploaded pictures and PDFs in a folder outside wwwroot, so they open only through an action that checks who is asking.
    /// Checks extension, size and the file's real signature.
    /// </summary>
    public sealed class PrivateFileStore
    {
        public const long MaxBytes = 5 * 1024 * 1024;
        public const string Accept = ".jpg,.jpeg,.png,.webp,.pdf";

        private static readonly Dictionary<string, (byte[] Signature, string ContentType)> Types = new()
        {
            [".pdf"]  = ("%PDF"u8.ToArray(), "application/pdf"),
            [".jpg"]  = (new byte[] { 0xFF, 0xD8, 0xFF }, "image/jpeg"),
            [".jpeg"] = (new byte[] { 0xFF, 0xD8, 0xFF }, "image/jpeg"),
            [".png"]  = (new byte[] { 0x89, 0x50, 0x4E, 0x47 }, "image/png"),
            [".webp"] = ("RIFF"u8.ToArray(), "image/webp"),
        };

        private readonly string _folder;

        /// <param name="folder">Folder under the application root, e.g. "SupportCallFiles".</param>
        public PrivateFileStore(IWebHostEnvironment env, string folder) => _folder = Path.Combine(env.ContentRootPath, folder);

        private static string ExtensionOf(string name) => Path.GetExtension(name).ToLowerInvariant();

        /// <summary>Returns an error message, or null when the file can be stored.</summary>
        public static string? Check(IFormFile file)
        {
            var name = Path.GetFileName(file.FileName);
            if (!Types.TryGetValue(ExtensionOf(name), out var type)) return $"{name}: only JPG, PNG, WEBP and PDF files are allowed.";
            if (file.Length == 0) return $"{name} is empty.";
            if (file.Length > MaxBytes) return $"{name} is larger than 5 MB.";
            using var stream = file.OpenReadStream();
            var header = new byte[type.Signature.Length];
            return stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length && header.SequenceEqual(type.Signature)
                ? null : $"{name} is damaged or is not a real {ExtensionOf(name).TrimStart('.').ToUpperInvariant()} file.";
        }

        /// <summary>Saves a checked file under a random name and returns that name.</summary>
        public async Task<string> SaveAsync(IFormFile file)
        {
            Directory.CreateDirectory(_folder);
            var stored = $"{Guid.NewGuid():N}{ExtensionOf(file.FileName)}";
            await using var stream = File.Create(Path.Combine(_folder, stored));
            await file.CopyToAsync(stream);
            return stored;
        }

        /// <summary>Full path and content type of a stored file, or null when it is not on this server.</summary>
        public (string Path, string ContentType)? Find(string storedName)
        {
            var path = Path.Combine(_folder, Path.GetFileName(storedName));
            return File.Exists(path) && Types.TryGetValue(ExtensionOf(path), out var type) ? (path, type.ContentType) : null;
        }

        public void Delete(string storedName)
        {
            try { File.Delete(Path.Combine(_folder, Path.GetFileName(storedName))); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
        }
    }
}

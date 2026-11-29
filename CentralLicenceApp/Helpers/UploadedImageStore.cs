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
    /// Saves/deletes images uploaded for printed documents (letter head, footer, pictures in rich text)
    /// under wwwroot/uploads/{folder}. Checks extension, size and the file's real signature (magic bytes).
    /// </summary>
    public sealed class UploadedImageStore
    {
        public const long MaxBytes = 5 * 1024 * 1024;

        private static readonly Dictionary<string, byte[][]> Signatures = new()
        {
            [".png"]  = new[] { new byte[] { 0x89, 0x50, 0x4E, 0x47 } },
            [".jpg"]  = new[] { new byte[] { 0xFF, 0xD8, 0xFF } },
            [".jpeg"] = new[] { new byte[] { 0xFF, 0xD8, 0xFF } },
            [".gif"]  = new[] { "GIF8"u8.ToArray() },
            [".webp"] = new[] { "RIFF"u8.ToArray() },
        };

        private readonly IWebHostEnvironment _env;
        private readonly string _folder;
        private readonly string[] _allowed;

        /// <param name="folder">Sub-folder of wwwroot/uploads, e.g. "scope-of-work".</param>
        /// <param name="allowedExtensions">Lower-case extensions with dot; defaults to PNG/JPG/JPEG/GIF/WEBP.</param>
        public UploadedImageStore(IWebHostEnvironment env, string folder, params string[] allowedExtensions)
        {
            _env = env;
            _folder = folder;
            _allowed = allowedExtensions.Length > 0 ? allowedExtensions : Signatures.Keys.ToArray();
        }

        /// <summary>Human-readable list, e.g. "JPG, JPEG or PNG".</summary>
        public string AllowedText
        {
            get
            {
                var names = _allowed.Select(e => e.TrimStart('.').ToUpperInvariant()).ToList();
                return names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " or " + names[^1];
            }
        }

        /// <summary>Value for an &lt;input type=file accept&gt; attribute.</summary>
        public string AcceptAttribute => string.Join(",", _allowed);

        /// <summary>Returns an error message, or null when the file is an acceptable image.</summary>
        public string? Check(IFormFile? file)
        {
            if (file == null || file.Length == 0) return "Choose an image file.";
            if (file.Length > MaxBytes) return "Image must be 5 MB or smaller.";
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!_allowed.Contains(ext) || !Signatures.TryGetValue(ext, out var sigs))
                return $"Only {AllowedText} images are allowed.";

            using var stream = file.OpenReadStream();
            var header = new byte[8];
            var read = stream.Read(header, 0, header.Length);
            return sigs.Any(sig => read >= sig.Length && header.AsSpan(0, sig.Length).SequenceEqual(sig))
                ? null
                : "The file is not a valid image.";
        }

        /// <summary>Saves a valid image and returns its web path; null when there is no file or it is invalid.</summary>
        public async Task<string?> SaveAsync(IFormFile? file)
        {
            if (file == null || file.Length == 0 || Check(file) != null) return null;
            var dir = Path.Combine(_env.WebRootPath, "uploads", _folder);
            Directory.CreateDirectory(dir);
            var fileName = $"{Guid.NewGuid():N}{Path.GetExtension(file.FileName).ToLowerInvariant()}";
            await using (var stream = File.Create(Path.Combine(dir, fileName)))
                await file.CopyToAsync(stream);
            return $"/uploads/{_folder}/{fileName}";
        }

        /// <summary>New upload wins; otherwise remove if asked; otherwise keep the current path.</summary>
        public async Task<string?> ReplaceAsync(string? currentPath, IFormFile? newFile, bool remove)
        {
            if (newFile != null && newFile.Length > 0)
            {
                var saved = await SaveAsync(newFile);
                if (saved != null) { Delete(currentPath); return saved; }
            }
            if (remove) { Delete(currentPath); return null; }
            return currentPath;
        }

        /// <summary>
        /// Copies an image saved by this store to a new file (so two records never share one file:
        /// deleting/replacing one must not break the other). Returns the new path, or null if not copyable.
        /// </summary>
        public async Task<string?> CopyAsync(string? webPath)
        {
            var prefix = $"/uploads/{_folder}/";
            if (string.IsNullOrWhiteSpace(webPath) || !webPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
            var src = Path.Combine(_env.WebRootPath, "uploads", _folder, Path.GetFileName(webPath));
            if (!File.Exists(src)) return null;
            var name = $"{Guid.NewGuid():N}{Path.GetExtension(src).ToLowerInvariant()}";
            await using (var from = File.OpenRead(src))
            await using (var to = File.Create(Path.Combine(_env.WebRootPath, "uploads", _folder, name)))
                await from.CopyToAsync(to);
            return $"/uploads/{_folder}/{name}";
        }

        /// <summary>Deletes a file previously saved by this store (ignores anything outside its folder).</summary>
        public void Delete(string? webPath)
        {
            var prefix = $"/uploads/{_folder}/";
            if (string.IsNullOrWhiteSpace(webPath) || !webPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return;
            var full = Path.Combine(_env.WebRootPath, "uploads", _folder, Path.GetFileName(webPath));
            try { if (File.Exists(full)) File.Delete(full); } catch (IOException) { /* best effort */ }
        }
    }
}

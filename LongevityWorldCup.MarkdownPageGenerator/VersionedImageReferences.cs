using System.Security.Cryptography;
using System.Text.RegularExpressions;

internal static class VersionedImageReferences
{
    // Generate before publish. The normal HTML asset version then covers both the
    // container and its images, without reading hundreds of flags on each page load.
    internal static void Generate(string websiteRoot)
    {
        var root = Path.Combine(websiteRoot, "wwwroot");
        Write("css/icons.css", "../assets/flags/", "/assets/flags/");
        Write("vendor/flag-icons/css/flag-icons.min.css", "../flags/", "/vendor/flag-icons/flags/");
        Write("assets/site.webmanifest", "/assets/", "/assets/");
        Write("assets/site-dark.webmanifest", "/assets/", "/assets/");

        void Write(string source, string prefix, string publicPrefix)
        {
            var template = File.ReadAllText(Path.Combine(root, source));
            var content = Regex.Replace(template, Regex.Escape(prefix) + @"[\w/-]+\.(?:png|svg|webp)", match =>
            {
                var url = publicPrefix + match.Value[prefix.Length..];
                using var file = File.OpenRead(Path.Combine(root, url[1..]));
                return url + "?v=" + Convert.ToHexStringLower(SHA256.HashData(file))[..16];
            });

            var output = Path.Combine(root, "versioned", source);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.WriteAllText(output, content);
        }
    }
}

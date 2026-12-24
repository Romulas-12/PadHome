#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace PadHome.Setup
{
    /// <summary>Файл, який треба завантажити й звірити.</summary>
    public sealed class Download
    {
        public Download(Version version, string address, string hash, long size) { Version = version; Address = address; Hash = hash; Size = size; }
        public Version Version { get; }
        public string Address { get; }
        /// <summary>SHA-256 або SHA-512, малими літерами: розрізняємо за довжиною.</summary>
        public string Hash { get; }
        /// <summary>Нуль, якщо наперед не відомо.</summary>
        public long Size { get; }
    }

    /// <summary>Рішення інсталятора, які можна перевірити без мережі й без змін у системі. Спільне для .NET Framework і тестів.</summary>
    public static class SetupLogic
    {
        private const string Repository = "https://github.com/Romulas-12/PadHome";
        /// <summary>Windows 11 24H2: старішої пакет PadHome не приймає.</summary>
        public const int MinBuild = 26100;

        private static XElement? Read(string json)
        {
            try { using (var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(json), XmlDictionaryReaderQuotas.Max)) return XElement.Load(reader); }
            catch (Exception ex) when (ex is XmlException || ex is FormatException || ex is InvalidOperationException) { return null; }   // зокрема порожня відповідь
        }

        private static string Text(XElement? e, string key) => e?.Element(key)?.Value ?? "";
        private static IEnumerable<XElement> Items(XElement? e, string key) => e?.Element(key)?.Elements() ?? Enumerable.Empty<XElement>();

        /// <summary>Останній випуск PadHome. Приймає лише файл із контрольною сумою й адресою самого проєкту.</summary>
        public static Download? PadHome(string json)
        {
            var root = Read(json);
            var tag = Regex.Match(Text(root, "tag_name"), @"\Av(\d{1,4}\.\d{1,4}\.\d{1,4})\z");
            if (!tag.Success || Text(root, "draft") == "true" || Text(root, "prerelease") == "true") return null;
            string version = tag.Groups[1].Value, name = $"PadHome-{version}.zip";
            foreach (var a in Items(root, "assets").Where(a => Text(a, "name") == name))
            {
                var digest = Regex.Match(Text(a, "digest"), @"\Asha256:([0-9a-f]{64})\z");
                if (digest.Success && Text(a, "browser_download_url") == $"{Repository}/releases/download/v{version}/{name}" && long.TryParse(Text(a, "size"), out long size) && size > 0 && size < 200000000)
                    return new Download(Version.Parse(version), Text(a, "browser_download_url"), digest.Groups[1].Value, size);
            }
            return null;
        }

        /// <summary>Найновіший .NET Desktop Runtime із переліку випусків Microsoft.</summary>
        public static Download? Runtime(string json)
        {
            foreach (var release in Items(Read(json), "releases"))
            {
                var desktop = release.Element("windowsdesktop");
                if (!Version.TryParse(Text(desktop, "version"), out var version)) continue;   // зокрема попередні версії, як-от 10.0.0-rc.1
                foreach (var f in Items(desktop, "files").Where(f => Text(f, "name") == "windowsdesktop-runtime-win-x64.exe"))
                    if (Text(f, "url").StartsWith("https://builds.dotnet.microsoft.com/", StringComparison.Ordinal) && Regex.IsMatch(Text(f, "hash"), @"\A[0-9a-fA-F]{128}\z"))
                        return new Download(version, Text(f, "url"), Text(f, "hash").ToLowerInvariant(), 0);
            }
            return null;
        }

        /// <param name="folders">Теки встановлених версій Microsoft.WindowsDesktop.App.</param>
        public static bool HasRuntime(IEnumerable<string> folders) => folders.Any(f => Version.TryParse(Path.GetFileName(f), out var v) && v.Major == 10);

        public static bool Matches(Stream file, string hash)
        {
            using (var algorithm = hash.Length == 128 ? (HashAlgorithm)SHA512.Create() : SHA256.Create())
                return hash.Length is 64 or 128 && string.Equals(BitConverter.ToString(algorithm.ComputeHash(file)).Replace("-", ""), hash, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Windows дає непідписаний пакет з однією назвою лише одному користувачеві ПК. Для іншого беремо свою назву: з відбитка його номера, без імені.
        /// </summary>
        public static string OtherName(string sid)
        {
            using (var sha = SHA256.Create()) return "PadHome.U" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(sid)), 0, 4).Replace("-", "");
        }

        /// <returns>null, якщо це не маніфест PadHome потрібної версії.</returns>
        public static string? Rename(string manifest, Version version, string name)
        {
            if (!Regex.IsMatch(manifest, $@"<Identity Name=""PadHome"" [^>]*Version=""{Regex.Escape(version.ToString())}\.0""") || !Regex.IsMatch(name, @"\A[A-Za-z0-9.-]{3,50}\z")) return null;
            return manifest.Replace("<Identity Name=\"PadHome\" ", $"<Identity Name=\"{name}\" ");
        }

        /// <summary>Пакет PadHome серед назв, що їх Windows веде для користувача: «PadHome.U1A2B3C4D_0.4.7.0_x64__1afdm7j3axrdm».</summary>
        /// <returns>Назва родини для запуску, назва пакета й версія.</returns>
        public static (string Full, string Name, string Family, Version Version)? Installed(IEnumerable<string> packages)
        {
            foreach (var full in packages)
            {
                var m = Regex.Match(full, @"\A(PadHome(?:\.[A-Za-z0-9.-]+)?)_(\d+\.\d+\.\d+)\.\d+_x64__([a-z0-9]{13})\z");
                if (m.Success) return (full, m.Groups[1].Value, m.Groups[1].Value + "_" + m.Groups[3].Value, Version.Parse(m.Groups[2].Value));
            }
            return null;
        }
    }
}

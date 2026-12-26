using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

internal readonly record struct PackageProcessIdentity(string? FullName, string? FamilyName, string? AppUserModelId);

internal readonly record struct PackageManifestInfo(string? DisplayName, string? LogoPath, bool IsMultiApp, bool IsKnown = false);

/// <summary>Reads public package identity for an already-open process handle.</summary>
internal static unsafe class PackageIdentityProbe
{
    private const int ErrorInsufficientBuffer = 122;
    private const int MaxPackageStringChars = 1024;

    internal static PackageProcessIdentity Read(nint processHandle)
    {
        if (processHandle == 0)
        {
            return default;
        }

        string? fullName = ReadProcessString(processHandle, 0);
        string? familyName = ReadProcessString(processHandle, 1);
        string? aumid = ReadProcessString(processHandle, 2);
        if (string.IsNullOrWhiteSpace(familyName) && !string.IsNullOrWhiteSpace(fullName))
        {
            familyName = DeriveFamilyName(fullName);
        }

        return new PackageProcessIdentity(
            string.IsNullOrWhiteSpace(fullName) ? null : fullName,
            string.IsNullOrWhiteSpace(familyName) ? null : familyName,
            string.IsNullOrWhiteSpace(aumid) ? null : aumid);
    }

    internal static string? GetPackagePathByFullName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return null;
        }

        char* buffer = stackalloc char[512];
        uint length = 512;
        int result = NativeMethods.GetPackagePathByFullName(fullName, ref length, buffer);
        if (result == 0)
        {
            return ReadNullTerminated(buffer, 512);
        }

        if (result != ErrorInsufficientBuffer || length <= 512 || length > 4096)
        {
            return null;
        }

        char[] managed = new char[length];
        fixed (char* retry = managed)
        {
            uint retryLength = (uint)managed.Length;
            if (NativeMethods.GetPackagePathByFullName(fullName, ref retryLength, retry) != 0)
            {
                return null;
            }

            return ReadNullTerminated(retry, managed.Length);
        }
    }

    internal static string? DeriveFamilyName(string? packageFullName)
    {
        if (string.IsNullOrWhiteSpace(packageFullName))
        {
            return null;
        }

        string full = packageFullName.Trim();
        int first = full.IndexOf('_');
        int last = full.LastIndexOf('_');
        if (first <= 0 || last <= first || last >= full.Length - 1)
        {
            return null;
        }

        return full[..first] + "_" + full[(last + 1)..];
    }

    private static string? ReadProcessString(nint handle, int kind)
    {
        char* buffer = stackalloc char[512];
        uint length = 512;
        int result = kind switch
        {
            0 => NativeMethods.GetPackageFullName(handle, ref length, buffer),
            1 => NativeMethods.GetPackageFamilyName(handle, ref length, buffer),
            _ => NativeMethods.GetApplicationUserModelId(handle, ref length, buffer),
        };
        if (result == 0)
        {
            return ReadNullTerminated(buffer, 512);
        }

        if (result != ErrorInsufficientBuffer || length <= 512 || length > MaxPackageStringChars)
        {
            return null;
        }

        char[] managed = new char[length];
        fixed (char* retry = managed)
        {
            uint retryLength = (uint)managed.Length;
            result = kind switch
            {
                0 => NativeMethods.GetPackageFullName(handle, ref retryLength, retry),
                1 => NativeMethods.GetPackageFamilyName(handle, ref retryLength, retry),
                _ => NativeMethods.GetApplicationUserModelId(handle, ref retryLength, retry),
            };
            return result == 0 ? ReadNullTerminated(retry, managed.Length) : null;
        }
    }

    private static string? ReadNullTerminated(char* buffer, int maxChars)
    {
        int length = 0;
        while (length < maxChars && buffer[length] != '\0')
        {
            length++;
        }

        return length == 0 ? null : new string(buffer, 0, length);
    }
}

/// <summary>Bounded cache for manifest-derived display name, logo and visible-app count per package.</summary>
internal sealed class PackageManifestCache
{
    private const int MaxEntries = 256;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, PackageManifestInfo> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _order = new();

    internal PackageManifestInfo Get(string packageFullName, string? aumid)
    {
        lock (_gate)
        {
            if (_cache.TryGetValue(packageFullName, out PackageManifestInfo cached))
            {
                return cached;
            }
        }

        PackageManifestInfo loaded = Load(packageFullName, aumid);
        lock (_gate)
        {
            if (_cache.TryGetValue(packageFullName, out PackageManifestInfo raced))
            {
                return raced;
            }

            if (_cache.Count >= MaxEntries && _order.TryDequeue(out string? oldest))
            {
                _cache.Remove(oldest);
            }

            _cache[packageFullName] = loaded;
            _order.Enqueue(packageFullName);
        }

        return loaded;
    }

    private static PackageManifestInfo Load(string packageFullName, string? aumid)
    {
        try
        {
            string? packagePath = PackageIdentityProbe.GetPackagePathByFullName(packageFullName);
            if (string.IsNullOrWhiteSpace(packagePath) || !Directory.Exists(packagePath))
            {
                return default;
            }

            string manifestPath = Path.Combine(packagePath, "AppxManifest.xml");
            return AppxManifestParser.ParseFile(manifestPath, packagePath, aumid);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return default;
        }
    }
}

/// <summary>
/// Bounded, DTD-disabled AppxManifest parser. Only direct plain-text display names and existing
/// PNG logos inside the package directory are accepted; resource references and unsafe paths fall back.
/// </summary>
internal static class AppxManifestParser
{
    private const long MaxManifestBytes = 1024 * 1024;
    private const long MaxLogoBytes = 2 * 1024 * 1024;
    private const int MaxXmlNodes = 50_000;
    private const int MaxDisplayNameLength = 256;
    private static readonly string[] s_logoAttributes =
    [
        "Square44x44Logo",
        "Square150x150Logo",
        "Logo",
        "SmallLogo",
        "Square30x30Logo",
        "Wide310x150Logo",
    ];

    internal static PackageManifestInfo ParseFile(string manifestPath, string packageRoot, string? aumid)
    {
        try
        {
            var info = new FileInfo(manifestPath);
            if (!info.Exists || info.Length <= 0 || info.Length > MaxManifestBytes)
            {
                return default;
            }

            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreWhitespace = true,
                MaxCharactersInDocument = MaxManifestBytes,
            };
            XDocument document;
            using (XmlReader reader = XmlReader.Create(manifestPath, settings))
            {
                document = XDocument.Load(reader, LoadOptions.None);
            }

            int nodes = 0;
            foreach (XElement unused in document.Descendants())
            {
                _ = unused;
                if (++nodes > MaxXmlNodes)
                {
                    return default;
                }
            }

            List<XElement> applications = [];
            foreach (XElement element in document.Descendants())
            {
                if (string.Equals(element.Name.LocalName, "Application", StringComparison.OrdinalIgnoreCase))
                {
                    applications.Add(element);
                }
            }

            var visibleApps = new List<(XElement Application, XElement Visual)>();
            for (int i = 0; i < applications.Count; i++)
            {
                XElement? visual = FindDescendant(applications[i], "VisualElements");
                if (visual is null)
                {
                    continue;
                }

                string? appListEntry = Attribute(visual, "AppListEntry")
                    ?? Attribute(applications[i], "AppListEntry");
                if (!string.IsNullOrEmpty(appListEntry)
                    && string.Equals(appListEntry, "none", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                visibleApps.Add((applications[i], visual));
            }

            string? appId = AumidApplicationId(aumid);
            XElement? matchedVisual = null;
            if (appId is not null)
            {
                for (int i = 0; i < visibleApps.Count; i++)
                {
                    if (string.Equals(Attribute(visibleApps[i].Application, "Id"), appId, StringComparison.OrdinalIgnoreCase))
                    {
                        matchedVisual = visibleApps[i].Visual;
                        break;
                    }
                }
            }

            if (matchedVisual is null && visibleApps.Count == 1)
            {
                matchedVisual = visibleApps[0].Visual;
            }

            string? displayName = CleanDisplayName(
                matchedVisual is null ? null : Attribute(matchedVisual, "DisplayName")
                    ?? Attribute(matchedVisual, "ShortName"));
            if (displayName is null && visibleApps.Count == 0)
            {
                displayName = CleanDisplayName(FindPackagePropertyText(document, "DisplayName"));
            }

            string? logoRelative = null;
            if (matchedVisual is not null)
            {
                for (int i = 0; i < s_logoAttributes.Length; i++)
                {
                    logoRelative = Attribute(matchedVisual, s_logoAttributes[i]);
                    if (!string.IsNullOrWhiteSpace(logoRelative))
                    {
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(logoRelative))
            {
                logoRelative = FindPackagePropertyText(document, "Logo");
            }

            string? logoPath = ResolveLogoPath(packageRoot, logoRelative);
            return new PackageManifestInfo(displayName, logoPath, visibleApps.Count > 1, IsKnown: true);
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return default;
        }
    }

    private static string? AumidApplicationId(string? aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid))
        {
            return null;
        }

        int separator = aumid.IndexOf('!');
        return separator > 0 && separator < aumid.Length - 1 ? aumid[(separator + 1)..] : null;
    }

    private static XElement? FindDescendant(XElement parent, string localName)
    {
        foreach (XElement element in parent.Descendants())
        {
            if (string.Equals(element.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase))
            {
                return element;
            }
        }

        return null;
    }

    private static string? FindPackagePropertyText(XDocument document, string propertyName)
    {
        foreach (XElement properties in document.Descendants())
        {
            if (!string.Equals(properties.Name.LocalName, "Properties", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (XElement child in properties.Elements())
            {
                if (string.Equals(child.Name.LocalName, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    return child.Value;
                }
            }
        }

        return null;
    }

    private static string? Attribute(XElement element, string name)
    {
        foreach (XAttribute attribute in element.Attributes())
        {
            if (string.Equals(attribute.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))
            {
                return attribute.Value;
            }
        }

        return null;
    }

    private static string? CleanDisplayName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string text = value.Trim();
        if (text.Length > MaxDisplayNameLength
            || text.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("ms-resource://", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("@{", StringComparison.Ordinal))
        {
            return null;
        }

        return text;
    }

    private static string? ResolveLogoPath(string packageRoot, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative))
        {
            return null;
        }

        try
        {
            string root = Path.GetFullPath(packageRoot);
            string normalizedRoot = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            string relativePath = relative.Trim().Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(relativePath))
            {
                return null;
            }

            string candidate = Path.GetFullPath(Path.Combine(root, relativePath));
            if (!candidate.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
                || !candidate.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var info = new FileInfo(candidate);
            if (!info.Exists || info.Length <= 0 || info.Length > MaxLogoBytes)
            {
                return null;
            }

            return candidate;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}

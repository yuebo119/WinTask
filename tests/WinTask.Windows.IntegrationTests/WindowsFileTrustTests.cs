using System;
using System.IO;
using System.Threading.Tasks;

namespace WinTask.Windows.IntegrationTests;

public sealed class WindowsFileTrustTests
{
    [Test]
    public async Task Signed_system_binary_reports_valid_signature_and_real_signer_name()
    {
        string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        FileTrustResult result = WindowsFileTrust.Verify(cmd, allowCatalog: true);
        await Assert.That(result.IsSigned).IsTrue();
        await Assert.That(result.IsValid).IsTrue();
        await Assert.That(result.Kind).IsEqualTo(FileTrustKind.Catalog);
        await Assert.That(result.Signer ?? string.Empty).Contains("Microsoft").WithComparison(StringComparison.OrdinalIgnoreCase);
    }

    [Test]
    public async Task Unsigned_temp_file_reports_unsigned_without_fake_validity()
    {
        string path = Path.Combine(Path.GetTempPath(), "wintask-unsigned-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            File.WriteAllText(path, "not signed");
            FileTrustResult result = WindowsFileTrust.Verify(path, allowCatalog: true);
            await Assert.That(result.IsSigned).IsFalse();
            await Assert.That(result.IsValid).IsFalse();
        }
        finally
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
            }
        }
    }

    [Test]
    public async Task Missing_file_reports_unknown_instead_of_unsigned()
    {
        FileTrustResult result = WindowsFileTrust.Verify(Path.Combine(Path.GetTempPath(), "missing-" + Guid.NewGuid().ToString("N") + ".exe"));
        await Assert.That(result.IsSigned).IsNull();
        await Assert.That(result.IsValid).IsFalse();
        await Assert.That(result.Kind).IsEqualTo(FileTrustKind.Unknown);
    }
}

using System.Security.Cryptography;
using System.Text;
using NyanDesk.Server.Crypto;

namespace NyanDesk.Server.Tests;

/// <summary>
/// Tests for the encrypted <c>.xlkey</c> container: round-trip, tampering,
/// machine binding, permissions and the reset flow.
/// </summary>
public sealed class XlKeyTests
{
    private static readonly byte[] MasterMaterial = SHA256.HashData("nyandesk-test-master"u8);
    private static readonly byte[] MachineHash = SHA256.HashData("nyandesk-test-machine"u8);

    [Fact]
    public async Task Write_ThenRead_RoundTripsAndHidesPlaintext()
    {
        string directory = ServerTestHost.CreateTempDirectory();
        try
        {
            string path = XlKeyStore.GetPath(directory);
            string serverKey = ServerKeyGenerator.Generate();

            byte[] fingerprint = await XlKeyFile.WriteAsync(path, serverKey, MasterMaterial, MachineHash);

            Assert.Equal(XlKeyFile.ComputeFingerprint(serverKey), Convert.ToHexStringLower(fingerprint));
            Assert.True(File.Exists(path));

            byte[] raw = await File.ReadAllBytesAsync(path);
            Assert.Equal("NDXLKEY1", Encoding.ASCII.GetString(raw, 0, 8));
            Assert.DoesNotContain(serverKey, Encoding.UTF8.GetString(raw), StringComparison.Ordinal);

            (string read, byte[] readFingerprint) = await XlKeyFile.ReadAsync(path, MasterMaterial, MachineHash);
            Assert.Equal(serverKey, read);
            Assert.Equal(fingerprint, readFingerprint);

            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    File.GetUnixFileMode(path));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Read_RejectsTamperedCiphertext()
    {
        string directory = ServerTestHost.CreateTempDirectory();
        try
        {
            string path = XlKeyStore.GetPath(directory);
            await XlKeyFile.WriteAsync(path, ServerKeyGenerator.Generate(), MasterMaterial, MachineHash);

            byte[] raw = await File.ReadAllBytesAsync(path);
            raw[^1] ^= 0x01;
            await File.WriteAllBytesAsync(path, raw);

            XlKeyException error = await Assert.ThrowsAsync<XlKeyException>(
                () => XlKeyFile.ReadAsync(path, MasterMaterial, MachineHash));
            Assert.Equal(XlKeyFailure.AuthenticationFailed, error.Failure);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Read_RejectsTamperedHeader()
    {
        string directory = ServerTestHost.CreateTempDirectory();
        try
        {
            string path = XlKeyStore.GetPath(directory);
            await XlKeyFile.WriteAsync(path, ServerKeyGenerator.Generate(), MasterMaterial, MachineHash);

            byte[] raw = await File.ReadAllBytesAsync(path);
            raw[12] ^= 0xFF;
            await File.WriteAllBytesAsync(path, raw);

            XlKeyException error = await Assert.ThrowsAsync<XlKeyException>(
                () => XlKeyFile.ReadAsync(path, MasterMaterial, MachineHash));
            Assert.Equal(XlKeyFailure.AuthenticationFailed, error.Failure);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Read_RejectsUnsupportedVersion()
    {
        string directory = ServerTestHost.CreateTempDirectory();
        try
        {
            string path = XlKeyStore.GetPath(directory);
            await XlKeyFile.WriteAsync(path, ServerKeyGenerator.Generate(), MasterMaterial, MachineHash);

            byte[] raw = await File.ReadAllBytesAsync(path);
            raw[8] = 9;
            await File.WriteAllBytesAsync(path, raw);

            XlKeyException error = await Assert.ThrowsAsync<XlKeyException>(
                () => XlKeyFile.ReadAsync(path, MasterMaterial, MachineHash));
            Assert.Equal(XlKeyFailure.UnsupportedVersion, error.Failure);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Read_RejectsWrongMasterKey()
    {
        string directory = ServerTestHost.CreateTempDirectory();
        try
        {
            string path = XlKeyStore.GetPath(directory);
            await XlKeyFile.WriteAsync(path, ServerKeyGenerator.Generate(), MasterMaterial, MachineHash);

            byte[] otherMaster = SHA256.HashData("another-master"u8);
            XlKeyException error = await Assert.ThrowsAsync<XlKeyException>(
                () => XlKeyFile.ReadAsync(path, otherMaster, MachineHash));
            Assert.Equal(XlKeyFailure.AuthenticationFailed, error.Failure);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Read_ReportsMachineMismatch()
    {
        string directory = ServerTestHost.CreateTempDirectory();
        try
        {
            string path = XlKeyStore.GetPath(directory);
            await XlKeyFile.WriteAsync(path, ServerKeyGenerator.Generate(), MasterMaterial, MachineHash);

            byte[] otherMachine = SHA256.HashData("another-machine"u8);
            XlKeyException error = await Assert.ThrowsAsync<XlKeyException>(
                () => XlKeyFile.ReadAsync(path, MasterMaterial, otherMachine));
            Assert.Equal(XlKeyFailure.MachineMismatch, error.Failure);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Store_CreatesMasterKeyAlongsideEncryptedKey()
    {
        string directory = ServerTestHost.CreateTempDirectory();
        try
        {
            string serverKey = ServerKeyGenerator.Generate();
            XlKeyContent created = await XlKeyStore.CreateAsync(directory, serverKey);

            Assert.Equal(serverKey, created.ServerKey);
            Assert.True(File.Exists(MasterKeyFile.GetPath(directory)));

            XlKeyContent? loaded = await XlKeyStore.TryLoadAsync(directory);
            Assert.NotNull(loaded);
            Assert.Equal(serverKey, loaded!.ServerKey);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Reset_ReplacesKeyAndRemovesLegacyRecord()
    {
        string directory = ServerTestHost.CreateTempDirectory();
        try
        {
            string original = ServerKeyGenerator.Generate();
            await XlKeyStore.CreateAsync(directory, original);
            string legacyPath = ServerDataLayout.GetAdminKeyFilePath(directory);
            await File.WriteAllTextAsync(legacyPath, "{\"salt\":\"AA==\",\"hash\":\"AA==\"}");

            XlKeyContent reset = await XlKeyStore.ResetAsync(directory);

            Assert.False(File.Exists(legacyPath));
            Assert.NotEqual(original, reset.ServerKey);
            Assert.Equal(114, reset.ServerKey.Length);

            XlKeyContent? loaded = await XlKeyStore.TryLoadAsync(directory);
            Assert.NotNull(loaded);
            Assert.Equal(reset.ServerKey, loaded!.ServerKey);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Load_ReportsMissingFile()
    {
        string directory = ServerTestHost.CreateTempDirectory();
        try
        {
            Assert.Null(await XlKeyStore.TryLoadAsync(directory));

            XlKeyException error = await Assert.ThrowsAsync<XlKeyException>(
                () => XlKeyFile.ReadAsync(Path.Combine(directory, "missing.xlkey"), MasterMaterial, MachineHash));
            Assert.Equal(XlKeyFailure.Missing, error.Failure);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

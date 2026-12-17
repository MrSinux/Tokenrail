using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace ClaudeUsageMeter.Core.Secrets;

/// <summary>Where provider keys live. The app never writes keys anywhere else (no settings file, no log).</summary>
public interface ISecretStore
{
    string? Read(string name);
    /// <summary>Whether a key is stored, without reading it into memory.</summary>
    bool Exists(string name);
    void Write(string name, string secret);
    bool Delete(string name);
}

public static class SecretNames
{
    public const string AnthropicAdminKey = "anthropic-admin-key";
    public const string OpenAIAdminKey = "openai-admin-key";
}

/// <summary>
/// Windows Credential Manager (generic credentials, this user only, not roaming), target
/// "Tokenrail:&lt;name&gt;". Visible and removable in Control Panel &gt; Credential Manager &gt;
/// Windows Credentials. The secret is stored as UTF-16, the same as a credential added there by hand.
/// </summary>
public sealed class WindowsCredentialStore : ISecretStore
{
    public const string Prefix = "Tokenrail:";
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;

    public static string TargetFor(string name) => Prefix + name;

    public string? Read(string name)
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (!CredRead(TargetFor(name), CredTypeGeneric, 0, out var ptr))
        {
            var err = Marshal.GetLastWin32Error();
            if (err == ErrorNotFound) return null;
            throw new Win32Exception(err, "Couldn't read the key from Windows Credential Manager.");
        }
        try
        {
            var cred = Marshal.PtrToStructure<NativeCredential>(ptr);
            if (cred.CredentialBlob == IntPtr.Zero || cred.CredentialBlobSize == 0) return null;
            var bytes = new byte[cred.CredentialBlobSize];
            Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
            var secret = Encoding.Unicode.GetString(bytes);
            Array.Clear(bytes);
            return secret.Length == 0 ? null : secret;
        }
        finally
        {
            CredFree(ptr);
        }
    }

    public bool Exists(string name)
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (!CredRead(TargetFor(name), CredTypeGeneric, 0, out var ptr))
        {
            var err = Marshal.GetLastWin32Error();
            if (err == ErrorNotFound) return false;
            throw new Win32Exception(err, "Couldn't check Windows Credential Manager.");
        }
        try
        {
            // Only the size is looked at; the secret itself is never copied out.
            return Marshal.PtrToStructure<NativeCredential>(ptr).CredentialBlobSize > 0;
        }
        finally
        {
            CredFree(ptr);
        }
    }

    public void Write(string name, string secret)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Credential Manager is Windows only.");
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        var bytes = Encoding.Unicode.GetBytes(secret.Trim());
        var blob = Marshal.AllocHGlobal(bytes.Length);
        var target = Marshal.StringToHGlobalUni(TargetFor(name));
        var user = Marshal.StringToHGlobalUni("Tokenrail");
        var comment = Marshal.StringToHGlobalUni("Read-only usage and cost reads by Tokenrail");
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var cred = new NativeCredential
            {
                Type = CredTypeGeneric,
                TargetName = target,
                Comment = comment,
                CredentialBlobSize = (uint)bytes.Length,
                CredentialBlob = blob,
                Persist = CredPersistLocalMachine,
                UserName = user,
            };
            if (!CredWrite(ref cred, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Couldn't save the key to Windows Credential Manager.");
        }
        finally
        {
            // Wipe our copies of the secret before freeing them.
            Array.Clear(bytes);
            for (var i = 0; i < bytes.Length; i++) Marshal.WriteByte(blob, i, 0);
            Marshal.FreeHGlobal(blob);
            Marshal.FreeHGlobal(target);
            Marshal.FreeHGlobal(user);
            Marshal.FreeHGlobal(comment);
        }
    }

    public bool Delete(string name)
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (CredDelete(TargetFor(name), CredTypeGeneric, 0)) return true;
        var err = Marshal.GetLastWin32Error();
        if (err == ErrorNotFound) return false;
        throw new Win32Exception(err, "Couldn't remove the key from Windows Credential Manager.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public long LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);
}

/// <summary>For tests and demo mode.</summary>
public sealed class MemorySecretStore : ISecretStore
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    public string? Read(string name) => _values.TryGetValue(name, out var v) ? v : null;
    public bool Exists(string name) => _values.ContainsKey(name);
    public void Write(string name, string secret) => _values[name] = secret;
    public bool Delete(string name) => _values.Remove(name);
}

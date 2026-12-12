using System.Security.Cryptography;
using LiveDownloader.Core.Accounts;

namespace LiveDownloader.App;

internal sealed class WindowsAccountProtection : IAccountProtection
{
    public byte[] Protect(byte[] bytes, Guid id) =>
        ProtectedData.Protect(bytes, id.ToByteArray(), DataProtectionScope.CurrentUser);
    public byte[] Unprotect(byte[] bytes, Guid id) =>
        ProtectedData.Unprotect(bytes, id.ToByteArray(), DataProtectionScope.CurrentUser);
}

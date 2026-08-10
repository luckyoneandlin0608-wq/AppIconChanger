internal sealed class NativeAuthenticodeInfo
{
    public string Status = string.Empty;
    public string SignerSubject = string.Empty;
    public string Thumbprint = string.Empty;
    public string StatusCode = string.Empty;
    public bool HasEmbeddedSignature;
}

internal static class NativeAuthenticodeService
{
    private const uint WtdUiNone = 2;
    private const uint WtdRevokeNone = 0;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionIgnore = 0;
    private const uint WtdCacheOnlyUrlRetrieval = 0x00001000;
    private const int TrustENoSignature = unchecked((int)0x800B0100);
    private const int TrustEBadDigest = unchecked((int)0x80096010);
    private static readonly System.Guid WintrustActionGenericVerifyV2 = new System.Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct WintrustFileInfo
    {
        public uint cbStruct;
        public System.IntPtr pcwszFilePath;
        public System.IntPtr hFile;
        public System.IntPtr pgKnownSubject;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct WintrustData
    {
        public uint cbStruct;
        public System.IntPtr pPolicyCallbackData;
        public System.IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public System.IntPtr pFile;
        public uint dwStateAction;
        public System.IntPtr hWVTStateData;
        public System.IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
    }

    [System.Runtime.InteropServices.DllImport("wintrust.dll", ExactSpelling = true, PreserveSig = true)]
    private static extern int WinVerifyTrust(System.IntPtr hwnd, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] System.Guid actionId, System.IntPtr data);

    public static NativeAuthenticodeInfo Probe(string path)
    {
        NativeAuthenticodeInfo info = new NativeAuthenticodeInfo();
        if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
        {
            info.Status = "error";
            info.StatusCode = "file-not-found";
            return info;
        }

        try
        {
            using (System.Security.Cryptography.X509Certificates.X509Certificate2 certificate = ReadEmbeddedCertificate(path))
            {
                if (certificate != null)
                {
                    info.HasEmbeddedSignature = true;
                    info.SignerSubject = certificate.Subject ?? string.Empty;
                    info.Thumbprint = certificate.Thumbprint ?? string.Empty;
                }
            }
        }
        catch
        {
        }

        int result;
        try
        {
            result = Verify(path);
        }
        catch (System.Exception ex)
        {
            info.Status = "error";
            info.StatusCode = ex.GetType().Name;
            return info;
        }

        info.StatusCode = "0x" + unchecked((uint)result).ToString("X8");
        if (result == 0)
        {
            info.Status = "valid";
        }
        else if (result == TrustEBadDigest)
        {
            info.Status = "invalid";
        }
        else if (info.HasEmbeddedSignature)
        {
            info.Status = "untrusted";
        }
        else if (result == TrustENoSignature)
        {
            info.Status = "unsigned";
        }
        else
        {
            info.Status = "error";
        }
        return info;
    }

    public static void ApplyToDetection(DetectionInfo detection)
    {
        if (detection == null || string.IsNullOrWhiteSpace(detection.ResolvedExe) || !System.IO.File.Exists(detection.ResolvedExe))
        {
            return;
        }

        NativeAuthenticodeInfo signature = Probe(detection.ResolvedExe);
        detection.SignatureStatus = signature.Status;
        detection.SignerSubject = signature.SignerSubject;
        detection.SignatureStatusCode = signature.StatusCode;
        bool patchesExe = detection.HasRecommendedAction("exe-resource");
        detection.OperationRisk = GetOperationRisk(signature.Status, patchesExe);
        detection.ExpectedSignatureImpact = GetExpectedImpact(signature.Status, patchesExe);
    }

    public static bool IsSignedStatus(string status)
    {
        return string.Equals(status, "valid", System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals(status, "untrusted", System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals(status, "invalid", System.StringComparison.OrdinalIgnoreCase);
    }

    public static string GetOperationRisk(string signatureStatus, bool patchesExe)
    {
        if (!patchesExe)
        {
            return "safe";
        }
        return IsSignedStatus(signatureStatus) ? "elevated" : "normal";
    }

    public static string GetExpectedImpact(string signatureStatus, bool patchesExe)
    {
        if (!patchesExe)
        {
            return "EXE resources are not selected; the executable signature is not modified";
        }
        if (IsSignedStatus(signatureStatus))
        {
            return "EXE resource patching will invalidate the embedded Authenticode signature";
        }
        if (string.Equals(signatureStatus, "unsigned", System.StringComparison.OrdinalIgnoreCase))
        {
            return "no embedded Authenticode signature was detected";
        }
        return "signature impact could not be determined";
    }

    public static void SelfTest()
    {
        NativeAuthenticodeInfo current = Probe(System.Windows.Forms.Application.ExecutablePath);
        if (string.IsNullOrWhiteSpace(current.Status) || string.IsNullOrWhiteSpace(current.StatusCode))
        {
            throw new System.InvalidOperationException("Authenticode probe did not return a status for the current executable.");
        }

        string explorer = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.Windows), "explorer.exe");
        if (System.IO.File.Exists(explorer))
        {
            NativeAuthenticodeInfo signed = Probe(explorer);
            if (!signed.HasEmbeddedSignature || string.IsNullOrWhiteSpace(signed.SignerSubject) ||
                (!string.Equals(signed.Status, "valid", System.StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(signed.Status, "untrusted", System.StringComparison.OrdinalIgnoreCase)))
            {
                throw new System.InvalidOperationException("Authenticode probe did not recognize the signed Windows fixture.");
            }
        }
    }

    private static System.Security.Cryptography.X509Certificates.X509Certificate2 ReadEmbeddedCertificate(string path)
    {
        try
        {
            System.Security.Cryptography.X509Certificates.X509Certificate certificate =
                System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path);
            return certificate == null ? null : new System.Security.Cryptography.X509Certificates.X509Certificate2(certificate);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    private static int Verify(string path)
    {
        System.IntPtr pathPointer = System.IntPtr.Zero;
        System.IntPtr filePointer = System.IntPtr.Zero;
        System.IntPtr dataPointer = System.IntPtr.Zero;
        try
        {
            pathPointer = System.Runtime.InteropServices.Marshal.StringToCoTaskMemUni(System.IO.Path.GetFullPath(path));
            WintrustFileInfo fileInfo = new WintrustFileInfo();
            fileInfo.cbStruct = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(WintrustFileInfo));
            fileInfo.pcwszFilePath = pathPointer;
            filePointer = System.Runtime.InteropServices.Marshal.AllocCoTaskMem(System.Runtime.InteropServices.Marshal.SizeOf(typeof(WintrustFileInfo)));
            System.Runtime.InteropServices.Marshal.StructureToPtr(fileInfo, filePointer, false);

            WintrustData data = new WintrustData();
            data.cbStruct = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(WintrustData));
            data.dwUIChoice = WtdUiNone;
            data.fdwRevocationChecks = WtdRevokeNone;
            data.dwUnionChoice = WtdChoiceFile;
            data.pFile = filePointer;
            data.dwStateAction = WtdStateActionIgnore;
            data.dwProvFlags = WtdCacheOnlyUrlRetrieval;
            dataPointer = System.Runtime.InteropServices.Marshal.AllocCoTaskMem(System.Runtime.InteropServices.Marshal.SizeOf(typeof(WintrustData)));
            System.Runtime.InteropServices.Marshal.StructureToPtr(data, dataPointer, false);
            return WinVerifyTrust(System.IntPtr.Zero, WintrustActionGenericVerifyV2, dataPointer);
        }
        finally
        {
            if (dataPointer != System.IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeCoTaskMem(dataPointer);
            if (filePointer != System.IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeCoTaskMem(filePointer);
            if (pathPointer != System.IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeCoTaskMem(pathPointer);
        }
    }
}

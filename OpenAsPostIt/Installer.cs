using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OpenAsPostIt;

internal sealed record InstallResult(string Message, bool NeedsDeveloperMode);

/// <summary>
/// Installation / désinstallation, tout en un :
///  - menu contextuel classique (registre HKCU, sans droits administrateur) ;
///  - menu contextuel moderne de Windows 11 (package "sparse" enregistré via PowerShell).
/// </summary>
internal static class Installer
{
    private const string VerbName = "OpenAsPostIt";
    private const string MenuText = "Ouvrir en post-it";
    private const string PackageName = "OpenAsPostIt";

    private static readonly string[] Extensions =
    {
        ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".bmp", ".dib", ".gif", ".tif", ".tiff", ".ico"
    };

    private static bool IsWindows11 => Environment.OSVersion.Version.Build >= 22000;

    private static string PackageDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenAsPostIt", "Package");

    private static string ClassicKey(string ext) =>
        $@"Software\Classes\SystemFileAssociations\{ext}\shell\{VerbName}";

    // ------------------------------------------------------------------
    public static InstallResult Install()
    {
        string exe = Environment.ProcessPath
            ?? throw new InvalidOperationException("Chemin de l'exécutable introuvable.");

        InstallClassicMenu(exe);
        string message = "Entrée « Ouvrir en post-it » ajoutée au menu contextuel des images.";

        if (!IsWindows11) return new InstallResult(message, false);

        if (!IsDeveloperModeEnabled())
        {
            return new InstallResult(
                message + "\n\nSous Windows 11, elle se trouve dans « Afficher plus d'options ».\n" +
                "Pour l'avoir aussi directement dans le menu moderne, active le mode développeur " +
                "(Paramètres > Système > Pour les développeurs), puis relance l'installation.",
                NeedsDeveloperMode: true);
        }

        try
        {
            WriteModernPackage(exe);
            string manifest = Path.Combine(PackageDir, "AppxManifest.xml");
            string dir = Path.GetDirectoryName(exe)!;

            var (ok, output) = RunPowerShell(
                "$ErrorActionPreference='Stop'; " +
                $"Get-AppxPackage -Name {PackageName} | Remove-AppxPackage; " +
                $"Add-AppxPackage -Register '{Esc(manifest)}' -ExternalLocation '{Esc(dir)}'");

            message += ok
                ? "\n\nElle est aussi ajoutée au menu moderne de Windows 11.\n" +
                  "Si elle n'apparaît pas tout de suite, redémarre l'Explorateur Windows (ou la session)."
                : "\n\nL'ajout au menu moderne de Windows 11 a échoué :\n" + output;
        }
        catch (Exception ex)
        {
            message += "\n\nL'ajout au menu moderne de Windows 11 a échoué :\n" + ex.Message;
        }

        return new InstallResult(message, false);
    }

    public static string Uninstall()
    {
        foreach (string ext in Extensions)
            Registry.CurrentUser.DeleteSubKeyTree(ClassicKey(ext), throwOnMissingSubKey: false);

        if (IsWindows11)
        {
            try { RunPowerShell($"Get-AppxPackage -Name {PackageName} | Remove-AppxPackage"); } catch { }
            try { Directory.Delete(PackageDir, recursive: true); } catch { }
        }

        NotifyShell();
        return "Entrée « Ouvrir en post-it » supprimée.";
    }

    // ------------------------------------------------------------------
    //  Menu classique (registre)
    // ------------------------------------------------------------------
    private static void InstallClassicMenu(string exe)
    {
        foreach (string ext in Extensions)
        {
            using RegistryKey verb = Registry.CurrentUser.CreateSubKey(ClassicKey(ext));
            verb.SetValue("", MenuText);
            verb.SetValue("Icon", $"\"{exe}\",0");
            using RegistryKey cmd = verb.CreateSubKey("command");
            cmd.SetValue("", $"\"{exe}\" \"%1\"");
        }
        NotifyShell();
    }

    private static void NotifyShell() =>
        NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ASSOCCHANGED, 0, IntPtr.Zero, IntPtr.Zero);

    // ------------------------------------------------------------------
    //  Menu moderne Windows 11 (package sparse)
    // ------------------------------------------------------------------
    private static bool IsDeveloperModeEnabled()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock");
        return key?.GetValue("AllowDevelopmentWithoutDevLicense") is int v && v == 1;
    }

    private static void WriteModernPackage(string exe)
    {
        string assets = Path.Combine(PackageDir, "Assets");
        Directory.CreateDirectory(assets);

        // Logos du package, générés depuis l'icône de l'application
        using Bitmap? source = (AppIcon.Load(256) ?? AppIcon.Load(128))?.ToBitmap();
        foreach (var (name, size) in new[] { ("StoreLogo.png", 50), ("Square44x44Logo.png", 44), ("Square150x150Logo.png", 150) })
        {
            using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            if (source != null)
            {
                using var g = Graphics.FromImage(bmp);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(source, 0, 0, size, size);
            }
            bmp.Save(Path.Combine(assets, name), ImageFormat.Png);
        }

        string arch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "x86",
            _ => "x64"
        };
        string exeName = Path.GetFileName(exe);
        string clsid = ComIds.CommandClsid;
        string types = string.Join("\n", Extensions.Select(e =>
            $"            <desktop5:ItemType Type=\"{e}\"><desktop5:Verb Id=\"{VerbName}\" Clsid=\"{clsid}\" /></desktop5:ItemType>"));

        string xml = $$"""
<?xml version="1.0" encoding="utf-8"?>
<Package
  xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
  xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
  xmlns:uap10="http://schemas.microsoft.com/appx/manifest/uap/windows10/10"
  xmlns:desktop4="http://schemas.microsoft.com/appx/manifest/desktop/windows10/4"
  xmlns:desktop5="http://schemas.microsoft.com/appx/manifest/desktop/windows10/5"
  xmlns:com="http://schemas.microsoft.com/appx/manifest/com/windows10"
  xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
  IgnorableNamespaces="uap uap10 desktop4 desktop5 com rescap">

  <Identity Name="{{PackageName}}" Publisher="CN=OpenAsPostIt" Version="1.0.0.0" ProcessorArchitecture="{{arch}}" />

  <Properties>
    <DisplayName>OpenAsPostIt</DisplayName>
    <PublisherDisplayName>OpenAsPostIt</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
    <uap10:AllowExternalContent>true</uap10:AllowExternalContent>
  </Properties>

  <Resources>
    <Resource Language="en-us" />
  </Resources>

  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.22000.0" MaxVersionTested="10.0.26100.0" />
  </Dependencies>

  <Capabilities>
    <rescap:Capability Name="runFullTrust" />
  </Capabilities>

  <Applications>
    <Application Id="App" Executable="{{exeName}}" uap10:TrustLevel="mediumIL" uap10:RuntimeBehavior="win32App">
      <uap:VisualElements
        AppListEntry="none"
        DisplayName="OpenAsPostIt"
        Description="Ouvrir une image en post-it"
        BackgroundColor="transparent"
        Square150x150Logo="Assets\Square150x150Logo.png"
        Square44x44Logo="Assets\Square44x44Logo.png" />

      <Extensions>
        <desktop4:Extension Category="windows.fileExplorerContextMenus">
          <desktop4:FileExplorerContextMenus>
{{types}}
          </desktop4:FileExplorerContextMenus>
        </desktop4:Extension>

        <com:Extension Category="windows.comServer">
          <com:ComServer>
            <com:ExeServer Executable="{{exeName}}" Arguments="-Embedding">
              <com:Class Id="{{clsid}}" DisplayName="OpenAsPostIt menu contextuel" />
            </com:ExeServer>
          </com:ComServer>
        </com:Extension>
      </Extensions>
    </Application>
  </Applications>
</Package>
""";
        File.WriteAllText(Path.Combine(PackageDir, "AppxManifest.xml"), xml, new System.Text.UTF8Encoding(false));
    }

    private static string Esc(string s) => s.Replace("'", "''");

    private static (bool Ok, string Output) RunPowerShell(string script)
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(script);

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("PowerShell introuvable.");
        var err = p.StandardError.ReadToEndAsync();
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode == 0, (err.Result + output).Trim());
    }
}

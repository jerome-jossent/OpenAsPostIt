[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

namespace OpenAsPostIt;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        try
        {
            // Lancé par l'Explorateur comme serveur COM du menu Windows 11
            if (args.Any(a => a.TrimStart('-', '/').Equals("Embedding", StringComparison.OrdinalIgnoreCase)))
            {
                ComServer.Run();
                return 0;
            }

            if (args.Length >= 1)
            {
                switch (args[0].ToLowerInvariant())
                {
                    case "--install":
                        ShowInstallResult(Installer.Install());
                        return 0;

                    case "--uninstall":
                        MessageBox.Show(Installer.Uninstall(), "Post-it",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return 0;
                }

                if (File.Exists(args[0]))
                {
                    Application.Run(new PostItForm(args[0]));
                    return 0;
                }
            }

            // Lancement sans argument : petit assistant
            var answer = MessageBox.Show(
                "Ajouter « Ouvrir en post-it » au menu contextuel des images ?\n\n" +
                "Oui = installer\nNon = désinstaller\nAnnuler = ne rien faire",
                "Post-it", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);

            if (answer == DialogResult.Yes) ShowInstallResult(Installer.Install());
            else if (answer == DialogResult.No)
                MessageBox.Show(Installer.Uninstall(), "Post-it", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Post-it – erreur", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static void ShowInstallResult(InstallResult result)
    {
        if (!result.NeedsDeveloperMode)
        {
            MessageBox.Show(result.Message, "Post-it", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var open = MessageBox.Show(result.Message + "\n\nOuvrir les paramètres développeur maintenant ?",
            "Post-it", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (open == DialogResult.Yes)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:developers") { UseShellExecute = true });
    }
}

/// <summary>Icône de l'application (embarquée dans l'exe).</summary>
internal static class AppIcon
{
    public static Icon? Load(int? size = null)
    {
        try
        {
            using Stream? s = typeof(AppIcon).Assembly.GetManifestResourceStream("OpenAsPostIt.ico");
            if (s == null) return null;
            return size is int n ? new Icon(s, n, n) : new Icon(s);
        }
        catch { return null; }
    }
}

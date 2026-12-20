using System.Diagnostics;

namespace InstallOpenAsPostIt;

/// <summary>Petit lanceur : exécute "OpenAsPostIt.exe --install" situé dans le même dossier.</summary>
internal static class Program
{
    [STAThread]
    private static int Main()
    {
        string dir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        string exe = Path.Combine(dir, "OpenAsPostIt.exe");

        if (!File.Exists(exe))
        {
            MessageBox.Show("OpenAsPostIt.exe est introuvable dans le même dossier que ce programme.",
                "Installation de Post-it", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        Process.Start(new ProcessStartInfo(exe, "--install") { UseShellExecute = false })?.Dispose();
        return 0;
    }
}

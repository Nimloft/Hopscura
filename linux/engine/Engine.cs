// Runs Hopscura's scripts, with the same arguments as PowerShell's own program. dns-relay.cs is built in beside it.
public static class Engine {
    public static int Main(string[] arguments) {
        // PowerShell reads these when it starts. It must not report to Microsoft or look for updates of itself.
        System.Environment.SetEnvironmentVariable("POWERSHELL_TELEMETRY_OPTOUT", "1");
        System.Environment.SetEnvironmentVariable("POWERSHELL_UPDATECHECK", "Off");
        return Microsoft.PowerShell.UnmanagedPSEntry.Start(arguments, arguments.Length);
    }
}

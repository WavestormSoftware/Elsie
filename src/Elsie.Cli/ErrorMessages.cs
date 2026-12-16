namespace Elsie.Cli;

internal static class ErrorMessages
{
    public static string PortInUse(bool watch = true) =>
        "Error: port is already in use. Stop the other process, or pick another port with: "
        + (watch ? "elsie dev -- " : "elsie dev --no-watch -- ")
        + "--urls http://127.0.0.1:5001";
}

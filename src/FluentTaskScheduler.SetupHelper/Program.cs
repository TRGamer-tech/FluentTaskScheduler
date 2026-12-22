namespace FluentTaskScheduler.SetupHelper;

internal static class Program
{
    /// <summary>
    /// <c>keep &lt;folder&gt; &lt;safe place&gt;</c> before the older version is removed, and
    /// <c>put-back &lt;safe place&gt; &lt;folder&gt;</c> afterwards.
    /// </summary>
    /// <returns>Zero, or the error code of what went wrong: Windows Installer writes it to its log.</returns>
    private static int Main(string[] args)
    {
        try
        {
            switch (args.Length == 3 ? args[0] : "")
            {
                case "keep":
                    UserFiles.Keep(folder: args[1], safePlace: args[2]);
                    return 0;
                case "put-back":
                    UserFiles.PutBack(safePlace: args[1], folder: args[2]);
                    return 0;
                default:
                    return 1;
            }
        }
        catch (Exception ex)
        {
            return ex.HResult;
        }
    }
}

namespace FluentTaskScheduler.SetupHelper;

internal static class Program
{
    /// <summary>
    /// The Setup runs this up to three times when it finds an older version: <c>end &lt;app&gt;</c>
    /// first of all, <c>keep &lt;folder&gt; &lt;safe place&gt;</c> before it removes that version,
    /// and <c>put-back &lt;safe place&gt; &lt;folder&gt;</c> afterwards.
    /// </summary>
    /// <returns>Zero, or the error code of what went wrong: Windows Installer writes it to its log.</returns>
    private static int Main(string[] args)
    {
        try
        {
            switch (args.FirstOrDefault(), args.Length)
            {
                case ("end", 2):
                    return RunningApp.End(args[1], TimeSpan.FromSeconds(15)) ? 0 : 1;
                case ("keep", 3):
                    UserFiles.Keep(folder: args[1], safePlace: args[2]);
                    return 0;
                case ("put-back", 3):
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

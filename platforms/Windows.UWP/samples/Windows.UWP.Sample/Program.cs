namespace UwpSample;

public static class Program
{
    public static void Main(string[] args)
    {
        try
        {
            global::WinRT.ComWrappersSupport.InitializeComWrappers();
            global::Windows.UI.Xaml.Application.Start(_ => new App());
        }
        catch (Exception exception)
        {
            StartupLog.Write(exception);
            throw;
        }
    }
}

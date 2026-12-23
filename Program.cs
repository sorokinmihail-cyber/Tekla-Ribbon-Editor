namespace RibbonEditor;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new Editor(args.FirstOrDefault()));
    }
}

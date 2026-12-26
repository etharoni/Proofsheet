using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

#if TESTS
[assembly: AssemblyTitle("Proofsheet test suite")]
[assembly: AssemblyDescription("Check photo imports, layout, export and project editing in Proofsheet")]
#else
[assembly: AssemblyTitle("Proofsheet")]
[assembly: AssemblyDescription("Create printable photo contact sheets offline")]
#endif
[assembly: AssemblyProduct("Proofsheet")]
[assembly: AssemblyVersion("1.0.1.0")]
[assembly: AssemblyFileVersion("1.0.1.0")]

namespace Proofsheet
{
    public static class Program
    {
        public static T Resource<T>(string name)
        {
            using (var stream = Samples.Asset(name + ".xaml")) return (T)XamlReader.Load(stream);
        }

        public static Application Initialize()
        {
            var app = new Application();
            app.Resources.MergedDictionaries.Add(Resource<ResourceDictionary>("Theme"));
            return app;
        }

        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                var app = Initialize();
                var editor = new Editor();
                app.MainWindow = editor.Window;
                if (args.Length > 0)
                    editor.Window.ContentRendered += delegate { editor.StartWith(args); };
                app.Run(editor.Window);
            }
            catch (Exception error)
            {
                MessageBox.Show(error.GetBaseException().Message, "Proofsheet couldn't continue", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}

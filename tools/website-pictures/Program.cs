using System;
using System.Reflection;
using System.Threading;

namespace HolyLogger.Pictures
{
    static class Program
    {
        // sandbox, folder for the pictures, folder of the invented data, scene
        [STAThread]
        static int Main(string[] a)
        {
            Stage.Out = a[1]; Stage.Data = a[2];
            new Thread(() => { Thread.Sleep(200000); Stage.Say("PROBLEM It took too long"); Environment.Exit(4); }) { IsBackground = true }.Start();
            try
            {
                Stage.Open(a[0]);
                switch (a[3])
                {
                    case "front": MainScene.Front(); break;
                    case "tour": MainScene.Tour(); break;
                    case "layout": MainScene.Layout(); break;
                    case "cluster": ClusterScene.Small(); break;
                    case "cluster-tall": ClusterScene.Tall(); break;
                    case "decoder": DecoderScene.Show(1040, 352, 8); break;
                    case "decoder-low": DecoderScene.Show(1031, 215, 4); break;
                    case "workshop": LogScenes.Workshop(); break;
                    case "fixer": LogScenes.Fixer(); break;
                    case "radio-setup": RadioSetupScene.Show(); break;
                    default: throw new Exception("No such scene: " + a[3]);
                }
                Stage.Say("DONE");
                Environment.Exit(0);
            }
            catch (Exception e)
            {
                while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
                Stage.Say("PROBLEM " + e.Message.Replace("\r\n", " ")); Stage.Say(e.ToString());
                Environment.Exit(1);
            }
            return 0;
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static HolyLogger.Pictures.Stage;

namespace HolyLogger.Pictures
{
    // The CW Decoder window really reads this: Morse made here, at the speed of a real station, with a little noise.
    // It takes as long as the sending does, about a minute and a half.
    static class DecoderScene
    {
        static readonly Dictionary<char,string> M=new Dictionary<char,string>{{'A',".-"},{'B',"-..."},{'C',"-.-."},{'D',"-.."},{'E',"."},{'F',"..-."},{'G',"--."},{'H',"...."},{'I',".."},{'J',".---"},{'K',"-.-"},{'L',".-.."},{'M',"--"},{'N',"-."},{'O',"---"},{'P',".--."},{'Q',"--.-"},{'R',".-."},{'S',"..."},{'T',"-"},{'U',"..-"},{'V',"...-"},{'W',".--"},{'X',"-..-"},{'Y',"-.--"},{'Z',"--.."},{'1',".----"},{'2',"..---"},{'3',"...--"},{'4',"....-"},{'5',"....."},{'6',"-...."},{'7',"--..."},{'8',"---.."},{'9',"----."},{'0',"-----"}};
 static short[] Sound(int rate){
  var on=new List<KeyValuePair<double,double[]>>(); double t=2.0; // start, {length,note}
  Action<string,double,double> send=(txt,wpm,hz)=>{ double d=1.2/wpm; foreach(var w in txt.Split(' ')){ foreach(char c in w){ foreach(char e in M[c]){ double l=(e=='.'?1:3)*d; on.Add(new KeyValuePair<double,double[]>(t,new[]{l,hz})); t+=l+d; } t+=2*d; } t+=4*d; } t+=1.4; };
  send("CQ CQ DE P5HOLY P5HOLY K",26,600); send("P5HOLY DE 4Z5SL 4Z5SL K",23,640); send("4Z5SL UR 5NN 5NN BK",26,600);
  send("CQ DE JA1HOLY JA1HOLY K",24,570); send("CQ DE K5HOLY K5HOLY K",28,625); send("CQ DE DL7HOLY DL7HOLY K",25,590);
  send("CQ DE 3B8HOLY 3B8HOLY K",27,630); send("CQ CQ DE F5HOLY F5HOLY K",25,600);
  t+=1.7-1.4; var x=new double[(int)(t*rate)]; var r=new Random(5); foreach(var k in on){ int a=(int)(k.Key*rate),n=(int)(k.Value[0]*rate),ramp=rate*5/1000; for(int i=0;i<n;i++){ double g=Math.Min(1,Math.Min(i,n-i)/(double)ramp); x[a+i]+=6500*g*Math.Sin(2*Math.PI*k.Value[1]*(a+i)/rate); } }
  double s1=0,s2=0,q=2*Math.Cos(2*Math.PI*600/rate),p=0.985; for(int i=0;i<x.Length;i++){ double nz=(r.NextDouble()+r.NextDouble()-1)*60; double y=nz+p*q*s1-p*p*s2; s2=s1; s1=y; x[i]+=y; }
  return x.Select(v=>(short)Math.Max(-32000,Math.Min(32000,v))).ToArray(); }

        static void Hook(object from, string ev, CwDecodeWindow w, string method)
        {
            var e = from.GetType().GetEvent(ev, Any); var m = typeof(CwDecodeWindow).GetMethod(method, Any);
            if (e == null || m == null) throw new Exception("The CW Decoder has no " + ev + " / " + method + " any more");
            e.AddEventHandler(from, Delegate.CreateDelegate(e.EventHandlerType, w, m));
        }

        static readonly string[] Sent = { "CQ CQ DE P5HOLY P5HOLY K", "P5HOLY DE 4Z5SL 4Z5SL K", "4Z5SL UR 5NN 5NN BK", "CQ DE JA1HOLY JA1HOLY K", "CQ DE K5HOLY K5HOLY K", "CQ DE DL7HOLY DL7HOLY K", "CQ DE 3B8HOLY 3B8HOLY K", "CQ CQ DE F5HOLY F5HOLY K" };

        // lines: how many of them, from the last one, are seen and must be right
        public static void Show(double width, double height, int lines)
        {
            Set("CwPitchHz", 600); Settings.Save();
            // The answers of QRZ.com and of the alerts are given here; the inks and the frames are the program's own.
            var asked = (IDictionary)Get(typeof(QrzLookup), "Asked");
            Action answers = () => { foreach (string c in new[] { "P5HOLY", "JA1HOLY", "K5HOLY", "DL7HOLY", "3B8HOLY", "F5HOLY" }) asked[c] = Task.FromResult(new QrzResult { Answer = QrzAnswer.Registered }); };
            answers();
            CallsignLook.Ask = (c, b, m) => new CallsignAppearance
            {
                Ink = CallsignLook.InkOf(false, c == "P5HOLY", c == "JA1HOLY", c == "F5HOLY", true), Frame = CallsignLook.FrameOf(c == "DL7HOLY", c == "3B8HOLY"),
                AlertFrame = c == "K5HOLY" ? CallsignLook.AlertFrame : null, Star = c == "F5HOLY"
            };

            const int rate = 8000;
            var w = new CwDecodeWindow { Width = width, Height = height }; var card = Get(w, "_recorder");
            Put(card, "_thread", new Thread(() => { })); Put(card, "<ActualSampleRate>k__BackingField", rate);   // no sound card is opened
            w.Show(); Rest(500); w.Width = width; w.Height = height; w.RadioPitch(600); w.RadioFilter(500);

            var plain = new CwDecoder(rate);
            Hook(plain, "Text", w, "OnPlainText"); Hook(plain, "LetterTimed", w, "OnPlainLetterTimed"); Hook(plain, "WordGapTimed", w, "OnPlainWordGap");
            Put(w, "_plainRate", rate); Put(w, "_readerSeconds", 0.0);
            if (!CwDeepDecoder.Available) throw new Exception("The AI reader of the CW Decoder is not there");
            var deep = new CwDeepDecoder(rate) { PitchHz = 600 };
            Hook(deep, "Text", w, "OnDeepText"); Hook(deep, "LetterTimed", w, "OnDeepLetterTimed"); Hook(deep, "Reread", w, "OnDeepReread");
            Put(w, "_deep", deep); Put(w, "_decoder", plain); Get<DispatcherTimer>(w, "_screenTimer").Start();

            var sound = Sound(rate); int block = rate / 20; bool done = false;
            var feed = (Action<short[], int>)Delegate.CreateDelegate(typeof(Action<short[], int>), w, typeof(CwDecodeWindow).GetMethod("OnSamples", Any));
            var levels = card.GetType().GetFields(Any).Where(f => f.Name.IndexOf("evel", StringComparison.Ordinal) >= 0 && (f.FieldType == typeof(double) || f.FieldType == typeof(float))).ToArray();
            new Thread(() =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                for (int at = 0; at + block <= sound.Length; at += block)
                {
                    while (watch.Elapsed.TotalSeconds < (at + block) / (double)rate) Thread.Sleep(2);
                    var b = new short[block]; Array.Copy(sound, at, b, 0, block);
                    foreach (var f in levels) f.SetValue(card, f.FieldType == typeof(double) ? 0.35 : (object)0.35f);
                    feed(b, block);
                }
                done = true;
            }) { IsBackground = true }.Start();

            // Just before the end: the last letters still stand on the strip.
            double total = sound.Length / (double)rate; var began = DateTime.Now; bool taken = false;
            while (!done) { Rest(100); answers(); if (!taken && (DateTime.Now - began).TotalSeconds > total - 1.2) { taken = true; Picture(w); } }
            string text = string.Join(" ", All(w).OfType<System.Windows.Controls.RichTextBox>().Where(b => b.IsVisible).Select(b => new System.Windows.Documents.TextRange(b.Document.ContentStart, b.Document.ContentEnd).Text));
            Say("text " + text.Replace("\r\n", " / "));
            // Now and then it breaks a line in the wrong place, as on the air. update-website.ps1 then sends it again.
            var read = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
            if (!Sent.Skip(Sent.Length - lines).SequenceEqual(read.Skip(Math.Max(0, read.Length - lines)))) throw new Exception("The decoder did not read the demo Morse cleanly");
        }

        // The moving strip is drawn by a thread of its own, so it is not in the picture of the window: it is laid on it.
        static void Picture(CwDecodeWindow w)
        {
            var strip = Get(w, "_strip"); var place = (FrameworkElement)strip.GetType().GetProperty("Element", Any).GetValue(strip);
            var at = place.TransformToAncestor(w).Transform(new Point()); double sw = place.ActualWidth, sh = place.ActualHeight; BitmapSource moving = null;
            Get<Dispatcher>(strip, "_dispatcher").Invoke(new Action(() => { var b = new RenderTargetBitmap((int)(sw * 2), (int)(sh * 2), 192, 192, PixelFormats.Pbgra32); b.Render(Get<DrawingVisual>(strip, "_picture")); b.Freeze(); moving = b; }));
            var window = Draw(w, w.ActualWidth, w.ActualHeight); var both = new DrawingVisual();
            using (var d = both.RenderOpen()) { d.DrawImage(window, new Rect(0, 0, w.ActualWidth, w.ActualHeight)); d.DrawImage(moving, new Rect(at.X, at.Y, sw, sh)); }
            Save(Draw(both, w.ActualWidth, w.ActualHeight), "decoder");
            Place("strip", place, w);
            foreach (var b in All(w).OfType<System.Windows.Controls.RichTextBox>().Where(b => b.IsVisible)) Place("text", b, w);
        }
    }
}

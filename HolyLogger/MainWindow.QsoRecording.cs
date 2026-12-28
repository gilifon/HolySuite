using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace HolyLogger
{
    // Recording a QSO to a sound file and playing it back: the record and play keys, the bar, and the
    // folder the files go to.
    public partial class MainWindow
    {
        // ── RECORD AND PLAY, OVER THE MSG BUTTONS (his design, 2026-11-26) ──────────────────────────
        //
        // Record: the radio's sound as it comes into the computer on the USB line - the same recording
        // device the CW decoder listens to (Options > Listen to:). The button shows a black square while
        // it records; a second press stops, and a small window asks Save As: LAST / Save As... / Cancel.
        //
        // Play: a small window asks Play LAST / Play file... / Cancel, and the file goes on the air the
        // same way a Msg button sends a PC recording - same sound card, level and transmit switch (Tools >
        // Audio Messages). It plays to the end; Esc stops it, and so does a second press of Play.
        //
        // WRITTEN TO DISK AS IT COMES IN, not gathered in memory: a QSO can run for many minutes, and the
        // program is 32-bit. The file grows in the QSO Recordings folder and is moved to where he saves it.
        //
        // A FOLDER OF THEIR OWN (his request, 2026-11-26), not the Msg recordings' folder: beside the
        // database, next to Exported Logs and Deleted Logs. LAST lives there. Save As... and Play file...
        // may go anywhere he chooses - the Msg folder too, if he wants - and open there next time.

        const int QsoPlayNumber = 5;           // in _pcMsgNumber: the Play button, not a Msg key
        const int QsoRecordMaxMinutes = 60;    // a Record left running must not fill the disk

        WaveInRecorder _qsoRec;
        QsoWavWriter _qsoWav;
        DispatcherTimer _qsoRecWatch;

        static string QsoTempPath { get { return System.IO.Path.Combine(QsoDefaultFolder, "recording.tmp.wav"); } }

        // LAST is LAST.wav or LAST.mp3, as chosen in Options > General. Saving one removes the other; while
        // the MP3 is still being made both may be there, and the newer is the one to play.
        static string QsoLastFile(string extension) { return System.IO.Path.Combine(QsoDefaultFolder, "LAST" + extension); }
        static string QsoLastToPlay()
        {
            string wav = QsoLastFile(".wav"), mp3 = QsoLastFile(Mp3File.Extension);
            if (!System.IO.File.Exists(mp3)) return wav;
            if (!System.IO.File.Exists(wav)) return mp3;
            return System.IO.File.GetLastWriteTimeUtc(mp3) >= System.IO.File.GetLastWriteTimeUtc(wav) ? mp3 : wav;
        }

        const string QsoFolderName = "QSO Recordings";

        internal static string QsoDefaultFolder
        {
            get
            {
                try
                {
                    string data = DataAccess.GetInstance()?.DataFolder;
                    if (!string.IsNullOrWhiteSpace(data)) return System.IO.Path.Combine(data, QsoFolderName);
                }
                catch (Exception ex) { Log.Swallow(ex); }

                // Only if the database folder is somehow unknown. Documents always exists and is writable.
                return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                                              "HolyLogger " + QsoFolderName);
            }
        }

        // Shown in SSB only - and also while it is recording or playing, so it can always be stopped.
        // BOTH BUTTONS ALWAYS, GREY WITHOUT THEIR DEVICE (his request, 2026-12-13; until then a button with
        // no device was hidden, and nobody knew it existed). Record QSO works when the radio's sound card is
        // there, PLAY when the card to the radio is; a grey button's tooltip says what is missing, and a
        // click on it opens that setting (ShowQsoRecordSetting, ShowQsoPlaySetting).
        void PaintQsoAudioBar()
        {
            if (QsoAudioBar == null) return;
            try
            {
                bool ssb = !IsCwModeActive() && !IsRttyModeActive();
                bool recording = _qsoRec != null;
                bool playing = _pcMsgNumber == QsoPlayNumber || _qsoListenPlayer != null;
                bool canRecord = _radioSoundCardPresent || recording;
                bool canPlay = _radioSoundOutPresent || playing;

                QsoAudioBar.Visibility = ssb || recording || playing ? Visibility.Visible : Visibility.Collapsed;
                Btn_QsoRecord.Tag = canRecord ? null : QsoGreyTag;
                Btn_QsoPlay.Tag = canPlay ? null : QsoGreyTag;

                if (recording)
                {
                    // "Record" stays; "QSO" gives way to the black square - the stop sign (his design).
                    Btn_QsoRecord.Content = WordAndSquare("Record");
                    Btn_QsoRecord.ToolTip = "Recording. Press to stop.";
                }
                else
                {
                    Btn_QsoRecord.Content = "Record QSO";
                    Btn_QsoRecord.ToolTip = canRecord ? "Record the radio's sound. Press again to stop." : QsoRecordGrey;
                }

                if (playing)
                {
                    Btn_QsoPlay.Content = WordAndSquare("PLAY");
                    Btn_QsoPlay.ToolTip = "On the air. Press, or Esc, to stop.";
                }
                else
                {
                    Btn_QsoPlay.Content = "PLAY";
                    Btn_QsoPlay.ToolTip = canPlay ? "Send a recording on the air. Esc stops it." : QsoPlayGrey;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Why a button is grey: its tooltip, and the Setup Wizard's bubble.
        const string QsoRecordGrey = "Gray: the radio's sound was not found. Check that its cable is plugged in.\nClick on Record QSO to choose its device.";
        const string QsoPlayGrey = "Gray: the sound card to the radio was not found. Check that its cable is plugged in.\nClick on PLAY to choose it.";

        // The button's Tag while it is grey: MainWindow.xaml paints it grey by this.
        const string QsoGreyTag = "Grey";
        static bool IsQsoGrey(Button b) { return (b.Tag as string) == QsoGreyTag; }

        // A CLICK ON A GREY BUTTON OPENS WHAT IS MISSING (his request, 2026-12-13), with a red frame round the
        // line to set, as the decoders' gears do. Clicked during the Setup Wizard's tour, the line gets the
        // wizard's bubble too; after OK the window closes again and the tour goes on.
        void ShowQsoRecordSetting()
        {
            try
            {
                bool inTour = WizardSpotlight.Running;
                OptionsMenuItemMenuItem_Click(null, null);
                if (options == null) return;
                var win = options;
                win.GeneralItem.IsSelected = true;
                win.Activate();
                var g = win.GeneralSettingsControlControlInstance;
                if (g == null) return;
                g.ShowListenTo();
                if (inTour) LightQsoSetting(win, "Listen to: choose the device the radio's sound comes in on, "
                    + "usually the radio's own USB codec.\nWith System default, Record QSO stays gray.",
                    () => g.ListenToFrame, true);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        void ShowQsoPlaySetting()
        {
            try
            {
                bool inTour = WizardSpotlight.Running, closeAfter = _audioMessagesWindow == null;
                OpenAudioMessagesWindow(0);
                var win = _audioMessagesWindow;
                if (win == null) return;
                win.PointAtRadioCard();
                if (inTour) LightQsoSetting(win, "Sound card to the radio: choose the radio's own sound device, "
                    + "usually its USB codec.\nUntil it is chosen, PLAY stays gray.",
                    () => win.RadioCardLine, closeAfter);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // After the window has been laid out, or the box has no place on the screen yet.
        static void LightQsoSetting(Window win, string say, Func<FrameworkElement> box, bool closeAfter)
        {
            win.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    WizardSpotlight.ShowAside(win, new WizardSpotlight.Part(say, box()),
                        () => { if (closeAfter) { try { win.Close(); } catch (Exception swallowed) { Log.Swallow(swallowed); } } });
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }), DispatcherPriority.Loaded);
        }

        // "REC ■" / "PLAY ■": the word that stays, then the black square - the stop sign.
        static StackPanel WordAndSquare(string word)
        {
            var face = new StackPanel { Orientation = Orientation.Horizontal };
            face.Children.Add(new TextBlock { Text = word, VerticalAlignment = VerticalAlignment.Center });
            face.Children.Add(new Rectangle { Width = 14, Height = 14, Fill = Brushes.Black,
                                              Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            return face;
        }

        private void QsoAudioBar_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(AlignQsoAudioBar), DispatcherPriority.Loaded);
        }

        private void QsoAudioBar_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(AlignQsoAudioBar), DispatcherPriority.Loaded);
        }

        // Centred over the frame round the four Msg buttons, measured from where both really are.
        void AlignQsoAudioBar()
        {
            try
            {
                if (QsoAudioBar == null || PlayCommandsBorder == null) return;
                if (!QsoAudioBar.IsVisible || !PlayCommandsBorder.IsVisible) return;
                var parent = QsoAudioBar.Parent as UIElement;
                if (parent == null) return;

                double frameLeft = PlayCommandsBorder.TranslatePoint(new Point(0, 0), parent).X;
                // Record QSO is 22 px wider than it was (122, not 100: "Record" for "REC"); he wanted it
                // to grow to the left only, so centre as if it were still 100 and let the 22 stick out left.
                double grewLeft = Btn_QsoRecord.Width - 100;
                double left = frameLeft + (PlayCommandsBorder.ActualWidth - (QsoAudioBar.ActualWidth - grewLeft)) / 2 - grewLeft;
                if (left < 0) left = 0;
                if (Math.Abs(left - QsoAudioBar.Margin.Left) < 0.5) return;
                var m = QsoAudioBar.Margin;   // top and bottom stay as the XAML set them (the -1s)
                QsoAudioBar.Margin = new Thickness(left, m.Top, m.Right, m.Bottom);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void QsoRecord_Click(object sender, RoutedEventArgs e)
        {
            if (_qsoRec != null) StopQsoRecording(null);
            else if (IsQsoGrey(Btn_QsoRecord)) ShowQsoRecordSetting();
            else StartQsoRecording();
        }

        void StartQsoRecording()
        {
            string device = Properties.Settings.Default.CwDecodeInputDevice ?? string.Empty;

            // A named device that is not there would quietly record the default one (often the PC's own
            // microphone) - say so instead.
            if (device.Length > 0 && WaveInRecorder.FindDevice(WaveInRecorder.GetInputDeviceNames(), device) == null)
            {
                HolyMessageBox.ShowWarning("The radio's sound card (" + device + ") is not connected.\n\n"
                                         + "Is the radio on, and its USB cable in?", "Record", this);
                return;
            }

            WaveInRecorder rec = null;
            QsoWavWriter wav = null;
            try
            {
                rec = new WaveInRecorder();
                rec.Samples += OnQsoSamples;
                string error;
                if (!rec.Start(device, AudioMessages.VoiceRates, out error))
                {
                    rec.Samples -= OnQsoSamples;
                    rec.Dispose();
                    HolyMessageBox.ShowWarning("The radio's sound cannot be recorded.\n\n"
                                             + (string.IsNullOrEmpty(error) ? "The device cannot be opened." : error), "Record", this);
                    return;
                }

                System.IO.Directory.CreateDirectory(QsoDefaultFolder);
                wav = new QsoWavWriter(QsoTempPath, rec.ActualSampleRate);
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                if (rec != null) { try { rec.Samples -= OnQsoSamples; rec.Stop(); rec.Dispose(); } catch (Exception swallowed) { Log.Swallow(swallowed); } }
                if (wav != null) wav.Finish();
                HolyMessageBox.ShowWarning("The recording file cannot be made in\n" + QsoDefaultFolder, "Record", this);
                return;
            }

            rec.Failed += why => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_qsoRec == rec) StopQsoRecording(why);
            }));

            _qsoWav = wav;
            _qsoRec = rec;

            _qsoRecWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _qsoRecWatch.Tick += (s, args) =>
            {
                var w = _qsoWav;
                if (w != null && w.Rate > 0 && w.Samples >= (long)w.Rate * 60 * QsoRecordMaxMinutes)
                    StopQsoRecording("The recording stopped by itself after " + QsoRecordMaxMinutes + " minutes.");
            };
            _qsoRecWatch.Start();

            PaintQsoAudioBar();
        }

        // On the capture thread. The writer has its own lock.
        void OnQsoSamples(short[] block, int count)
        {
            var w = _qsoWav;
            if (w != null) w.Write(block, count);
        }

        // whyStopped: null when he pressed the square; otherwise what stopped it, said before saving.
        void StopQsoRecording(string whyStopped)
        {
            var rec = _qsoRec;
            var wav = _qsoWav;
            _qsoRec = null;
            _qsoWav = null;
            if (_qsoRecWatch != null) { _qsoRecWatch.Stop(); _qsoRecWatch = null; }

            if (rec != null)
            {
                try { rec.Samples -= OnQsoSamples; rec.Stop(); rec.Dispose(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            long samples = wav != null ? wav.Samples : 0;
            bool written = wav != null && wav.Finish();
            PaintQsoAudioBar();

            if (!string.IsNullOrEmpty(whyStopped))
                HolyMessageBox.ShowWarning(whyStopped, "Record", this);

            if (!written || samples == 0)
            {
                TryDelete(QsoTempPath);
                HolyMessageBox.ShowWarning("Nothing was recorded.", "Record", this);
                return;
            }

            while (true)
            {
                int choice = QsoAudioChoiceWindow.Ask(this, "Save Recording", "QsoSaveChoice", 1,
                                                      "Save As: LAST", "Save As...", "Cancel");
                if (choice == 0) { TryDelete(QsoTempPath); return; }

                string target;
                if (choice == 1) target = QsoLastFile(Mp3File.PreferredExtension);
                else
                {
                    target = BrowseQsoSave();
                    if (target == null) continue;   // closed the browse window: back to the three choices
                }

                bool saved = Mp3File.IsMp3(target) ? SaveQsoAsMp3(target, choice == 1) : MoveRecording(QsoTempPath, target);
                if (saved)
                {
                    if (choice == 1 && !Mp3File.IsMp3(target)) TryDelete(QsoLastFile(Mp3File.Extension));
                    if (choice == 2) RememberQsoFolder(target);
                    return;
                }
                HolyMessageBox.ShowWarning("The recording cannot be saved to\n" + target, "Record", this);
            }
        }

        // THE MP3 IS MADE IN THE BACKGROUND (an hour's recording takes the best part of a minute). First the
        // WAV goes to the same folder under the same name - so the next Record can start at once, LAST can be
        // played at once, and closing the program half way loses nothing - and it is deleted when the MP3 is
        // ready. If the MP3 cannot be made, that WAV is what he keeps, and he is told.
        System.Threading.Tasks.Task _qsoMp3Work = System.Threading.Tasks.Task.CompletedTask;

        bool SaveQsoAsMp3(string target, bool isLast)
        {
            string wav = System.IO.Path.ChangeExtension(target, ".wav");
            // Never over a WAV of his own with that name; and LAST.wav may still be in use by the one before.
            if ((!isLast && System.IO.File.Exists(wav)) || !MoveRecording(QsoTempPath, wav))
            {
                wav = System.IO.Path.ChangeExtension(target, null) + " " + DateTime.UtcNow.ToString("yyyy-MM-dd HHmmss") + ".wav";
                if (!MoveRecording(QsoTempPath, wav)) return false;
            }

            var before = _qsoMp3Work;        // one at a time, in order
            _qsoMp3Work = System.Threading.Tasks.Task.Run(async () =>
            {
                await before.ConfigureAwait(false);
                if (Mp3File.FromRecordedWav(wav, target)) { TryDelete(wav); return; }
                var told = Dispatcher.BeginInvoke(new Action(() =>
                    HolyMessageBox.ShowWarning("The MP3 file could not be made.\n\nThe recording was saved as a WAV file:\n" + wav, "Record", this)));
            });
            return true;
        }

        string BrowseQsoSave()
        {
            try
            {
                string call = TB_DXCallsign != null ? (TB_DXCallsign.Text ?? string.Empty).Trim() : string.Empty;
                foreach (char c in System.IO.Path.GetInvalidFileNameChars()) call = call.Replace(c, '-');
                string name = (call.Length > 0 ? call + " " : string.Empty) + DateTime.UtcNow.ToString("yyyy-MM-dd HHmm") + Mp3File.PreferredExtension;

                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "Save Recording",
                    Filter = Mp3File.SaveFilter,
                    DefaultExt = Mp3File.PreferredExtension,
                    FileName = name,
                    InitialDirectory = QsoFolder()
                };
                return dlg.ShowDialog(this) == true ? dlg.FileName : null;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // ── PLAY: ON THE AIR, OR ONLY IN HIS OWN SPEAKERS (his design, 2026-11-26) ──────────────────
        //
        // Transmit LAST / Transmit file: on the air, as a Msg key sends a PC recording.
        // Listen to LAST / Listen to file: on this computer's speakers only - the speakers chosen in
        // Audio Messages - and the radio stays on receive. Either one shows PLAY ■; a second press of
        // PLAY or Esc stops it. Starting one stops the other.
        AudioClipPlayer _qsoListenPlayer;
        bool _qsoReading;                  // a file is being read, before it plays

        private async void QsoPlay_Click(object sender, RoutedEventArgs e)
        {
            // A second press while it plays stops it, like a Msg button.
            if (_pcMsgNumber == QsoPlayNumber) { StopPcMessage(); return; }
            if (_qsoListenPlayer != null) { StopQsoListen(); return; }
            if (_qsoReading) return;
            if (IsQsoGrey(Btn_QsoPlay)) { ShowQsoPlaySetting(); return; }

            // No default button: a stray Enter must not put anything on the air.
            int choice = QsoAudioChoiceWindow.Ask(this, "Play Recording", "QsoPlayChoice", 0,
                "Transmit LAST", "Transmit file...", "Listen to LAST", "Listen to file...", "Cancel");
            if (choice == 0) return;

            bool transmit = choice == 1 || choice == 2;
            bool useLast = choice == 1 || choice == 3;
            string title = transmit ? "Transmit" : "Listen";

            string path;
            if (useLast)
            {
                path = QsoLastToPlay();
                if (!System.IO.File.Exists(path))
                {
                    HolyMessageBox.ShowWarning("There is no LAST recording yet.", title, this);
                    return;
                }
            }
            else
            {
                try
                {
                    // On the speakers while he chooses, also for Transmit: nothing goes on the air before he presses it.
                    StopQsoListen();
                    path = SoundBrowserWindow.Pick(this, new SoundBrowserWindow.Ask
                    {
                        Title = transmit ? "Transmit a recording" : "Listen to a recording",
                        Folder = QsoFolder(),
                        Device = AudioMessages.Settings.SpeakerDevice,
                        NewestFirst = true,
                        OnAir = transmit,
                        OkText = transmit ? "Transmit" : "OK"
                    });
                    if (path == null) return;
                    RememberQsoFolder(path);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); return; }
            }

            if (transmit && !RadioCardReady(0, title)) return;

            // Off the window's thread: a long MP3 takes seconds to unpack.
            short[] samples = null; int rate = 0;
            bool read;
            _qsoReading = true;
            try { read = await System.Threading.Tasks.Task.Run(() => AudioMessages.Load(path, out samples, out rate)); }
            finally { _qsoReading = false; }
            if (!read || samples == null || samples.Length == 0)
            {
                HolyMessageBox.ShowWarning("This file cannot be played:\n" + path + "\n\nChoose another MP3 or WAV file.", title, this);
                return;
            }

            // One at a time: a Msg going out, or a recording being listened to, stops first.
            if (_pcMsgNumber != 0) StopPcMessage();
            StopQsoListen();

            // The radio's SSB input to USB alone for it, like a Msg key (put back when it ends).
            if (transmit && !await SetRadioInputForPcSound()) return;

            if (transmit) SendClipOnAir(samples, rate, QsoPlayNumber, title);
            else ListenToClip(samples, rate);
        }

        void ListenToClip(short[] samples, int rate)
        {
            string error;
            uint device = WaveOutPlayer.ResolveDeviceId(AudioMessages.Settings.SpeakerDevice);
            AudioClipPlayer player = null;
            player = AudioClipPlayer.Start(samples, rate, device, 1.0, 0, () => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_qsoListenPlayer != player) return;   // already stopped by hand
                _qsoListenPlayer = null;
                PaintQsoAudioBar();
            })), out error);

            if (player == null)
            {
                HolyMessageBox.ShowWarning(string.IsNullOrEmpty(error) ? "The speakers cannot be opened." : error, "Listen", this);
                return;
            }
            _qsoListenPlayer = player;
            PaintQsoAudioBar();
        }

        /// <summary>Stops listening to a recording, if one is playing. True when something was stopped.</summary>
        bool StopQsoListen()
        {
            var p = _qsoListenPlayer;
            _qsoListenPlayer = null;
            if (p == null) return false;
            try { p.Stop(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            PaintQsoAudioBar();
            return true;
        }

        static string QsoFolder()
        {
            string f = AudioMessages.Settings.QsoFolder;
            if (!string.IsNullOrEmpty(f) && System.IO.Directory.Exists(f)) return f;
            string d = QsoDefaultFolder;
            try { System.IO.Directory.CreateDirectory(d); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return System.IO.Directory.Exists(d) ? d : string.Empty;
        }

        static void RememberQsoFolder(string file)
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(file);
                if (string.IsNullOrEmpty(dir)) return;
                AudioMessages.Settings.QsoFolder = dir;
                AudioMessages.SaveSettings();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        static bool MoveRecording(string from, string to)
        {
            try
            {
                if (string.Equals(System.IO.Path.GetFullPath(from), System.IO.Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase))
                    return true;
                string dir = System.IO.Path.GetDirectoryName(to);
                if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
                if (System.IO.File.Exists(to)) System.IO.File.Delete(to);
                System.IO.File.Move(from, to);
                return true;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        static void TryDelete(string path)
        {
            try { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }
    }
}

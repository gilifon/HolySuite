using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Win32;
using System.Collections.Specialized;
using System.Threading;
using System.Net;
using System.Xml.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using DXCCManager;
using HolyParser;
using System.Diagnostics;
using System.Net.Cache;
using System.Globalization;
using Blue.Windows;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Windows.Documents;
using System.Net.NetworkInformation;
using System.Windows.Media;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Windows.Controls.Primitives;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using System.Data.SQLite;

namespace HolyLogger
{
    // The picture box of the main window: the QRZ photo, the worked-before matrix or your own picture.
    public partial class MainWindow
    {
        private void ToggleMatrixControl()
        {
            // Only the matrix's own visibility changes with the setting. The form row and map keep
            // their full height either way, so hiding the matrix leaves an empty area of the same
            // size in its place and the rest of the GUI (log table below, map on the right) does not
            // move.
            MatrixC.Visibility = Properties.Settings.Default.IsShowMatrixControl
                ? Visibility.Visible
                : Visibility.Hidden;
            ApplyMatrixModes();

            // THE HEIGHT IS THE XAML'S TO DECIDE, NOT THIS METHOD'S. These two lines used to re-assert
            // 325 every time the matrix was shown or hidden, which silently overruled the form row and
            // the map set in MainWindow.xaml - so growing the form there changed nothing on screen and
            // the X-array was cut off at the bottom. Only the matrix's own visibility belongs here; the
            // comment above says as much, and now the code does too.
        }

        private void UpdateGraphicsBoxDisplay()
        {
            if (!Properties.Settings.Default.IsShowAzimuthControl)
            {
                return; // Graphics box is hidden, nothing to update
            }

            int mode = Properties.Settings.Default.MapAreaDisplayMode;

            // Always hide MapDisabledPanel first (it has highest ZIndex)
            MapDisabledPanel.Visibility = Visibility.Collapsed;

            // Hide all content options. (The map is not one of them any more: it has its own window,
            // and "Map" here now leaves the area empty - which is where that window sits when pinned.)
            CustomGraphicsBorder.Visibility = Visibility.Collapsed;
            QRZGraphicsBorder.Visibility = Visibility.Collapsed;
            CompassBorder.Visibility = Visibility.Collapsed;

            // Force UI update before showing new content
            this.UpdateLayout();

            switch (mode)
            {
                case -1: // None - show blank panel with background color
                    MapDisabledPanel.Visibility = Visibility.Visible;
                    break;
                case 0: // Map - its own window now; the area is left empty for it
                    MapDisabledPanel.Visibility = Visibility.Visible;
                    break;
                case 1: // Compass
                    CompassBorder.Visibility = Visibility.Visible;
                    UpdateCompassDisplay();
                    break;
                case 2: // QRZ Photo - in the box, or in its own window if a pinned map has the box
                    ApplyQrzPhotoPlacement();
                    break;
                case 3: // Custom Image
                    CustomGraphicsBorder.Visibility = Visibility.Visible;
                    LoadCustomImageToGraphicsBox();
                    // Force custom image to render immediately
                    CustomGraphicsBorder.InvalidateVisual();
                    CustomGraphicsBorder.UpdateLayout();
                    break;
                default:
                    MapDisabledPanel.Visibility = Visibility.Visible;
                    break;
            }
        }

        // WHERE THE QRZ PHOTO GOES. The operator picked "Photo from QRZ.com" for the picture area, but
        // a PINNED map lies exactly over that area and hides it. Pinning wins - it is the later, more
        // deliberate act - so the photo moves out into its own window, the same one that shows it when
        // the area is given to something else, at the place and size it was left at. Unpin the map and
        // the photo goes straight back into the area and that window closes.
        private bool QrzPhotoFitsInBox =>
            Properties.Settings.Default.IsShowAzimuthControl
            && Properties.Settings.Default.MapAreaDisplayMode == 2
            && !(_mapWindow != null && _mapWindow.IsVisible && _mapWindow.IsPinned);

        private void ApplyQrzPhotoPlacement()
        {
            // Only the photo setting is moved out of the way by a pinned map. The compass and a custom
            // image stay where they are; the operator said so.
            if (Properties.Settings.Default.MapAreaDisplayMode != 2) return;
            if (!Properties.Settings.Default.IsShowAzimuthControl) return;

            if (QrzPhotoFitsInBox)
            {
                QRZGraphicsBorder.Visibility = Visibility.Visible;
                MapDisabledPanel.Visibility = Visibility.Collapsed;
                LoadCurrentQRZPhotoToGraphicsBox();
                if (qrzPhotoWindow != null)
                {
                    SaveQrzPhotoWindowBounds(qrzPhotoWindow);
                    qrzPhotoWindow.Close();      // its Closed handler nulls it
                }
                return;
            }

            // The map has the area: leave it empty underneath and put the photo in its own window.
            QRZGraphicsBorder.Visibility = Visibility.Collapsed;
            Img_QRZGraphics.Source = null;
            MapDisabledPanel.Visibility = Visibility.Visible;
            if (!string.IsNullOrWhiteSpace(currentQrzImageUrl))
            {
                try { ShowQrzPhotoWindow(currentQrzImageUrl); }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        // Twice the 344-pixel height of QRZGraphicsBorder in the XAML, so the photo is still sharp at
        // 150% and 200% display scaling. Change it if that border's height changes.
        private const int QrzPhotoBoxDecodeHeight = 688;

        private async void LoadCurrentQRZPhotoToGraphicsBox()
        {
            string urlAtCall = currentQrzImageUrl;
            if (string.IsNullOrWhiteSpace(urlAtCall))
            {
                // No QRZ photo available - clear the image but background stays white
                Img_QRZGraphics.Source = null;
                return;
            }

            try
            {
                string normalized = urlAtCall.Trim();
                if (normalized.StartsWith("//"))
                {
                    normalized = "https:" + normalized;
                }

                // Download off the UI thread; decoding from memory afterwards is cheap. This keeps
                // the callsign box responsive instead of freezing for the whole photo download.
                byte[] data = await Helper.DownloadImageBytesAsync(normalized);

                // Discard if the photo was cleared or a newer callsign was looked up meanwhile.
                if (currentQrzImageUrl != urlAtCall) return;

                if (data == null || data.Length == 0)
                {
                    Img_QRZGraphics.Source = null;
                    return;
                }

                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = new MemoryStream(data);
                // Decoded at the size of the box it goes into, not the size it arrives at. QRZ photos
                // come as the operator uploaded them - some are 3000 pixels across, which is 24 MB of
                // memory once decoded, all of it to fill a box 344 pixels tall, and the CPU shrinks it
                // on every repaint. This costs nothing on a strong machine and a good deal on a weak
                // one, and it happens for every callsign looked up.
                //
                // Height only, so the proportions are WPF's to keep, and doubled so the picture is
                // still sharp on a 150% or 200% display. The pop-out photo window has its own download
                // and is deliberately left at full size - that is the one meant to be looked at.
                bitmap.DecodePixelHeight = QrzPhotoBoxDecodeHeight;
                bitmap.EndInit();
                bitmap.Freeze();
                Img_QRZGraphics.Source = bitmap;
            }
            catch
            {
                // Failed to load image - clear but keep white background
                Img_QRZGraphics.Source = null;
            }
        }

        private void LoadCustomImageToGraphicsBox()
        {
            string imagePath = Properties.Settings.Default.CustomMapImagePath;
            if (!string.IsNullOrEmpty(imagePath) && File.Exists(imagePath))
            {
                try
                {
                    BitmapImage bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(imagePath, UriKind.Absolute);
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache; // Force fresh load
                    bitmap.EndInit();
                    bitmap.Freeze(); // Freeze to improve performance
                    Img_CustomGraphics.Source = bitmap;
                }
                catch (Exception ex)
                {
                    // Log error and clear image
                    System.Diagnostics.Debug.WriteLine($"Failed to load custom image: {ex.Message}");
                    Img_CustomGraphics.Source = null;
                }
            }
            else
            {
                Img_CustomGraphics.Source = null;
            }
        }

        private void SetQrzPhoto(string imageUrl)
        {
            if (!Properties.Settings.Default.ShowPhotoFromQRZ)
            {
                ClearQrzPhoto();
                return;
            }

            if (string.IsNullOrWhiteSpace(imageUrl))
            {
                ClearQrzPhoto();
                return;
            }

            try
            {
                string normalized = imageUrl.Trim();
                if (normalized.StartsWith("//"))
                {
                    normalized = "https:" + normalized;
                }

                // Track current QRZ image URL
                currentQrzImageUrl = normalized;

                // Into the picture area when the photo is what that area is showing - and into its own
                // window when it is not, or when a pinned map is lying over the area (QrzPhotoFitsInBox).
                if (QrzPhotoFitsInBox)
                {
                    LoadCurrentQRZPhotoToGraphicsBox();
                }
                else
                {
                    ShowQrzPhotoWindow(normalized);
                }
            }
            catch
            {
                ClearQrzPhoto();
            }
        }

        private void ClearQrzPhoto()
        {
            // Clear tracked image URL
            currentQrzImageUrl = null;

            // Update graphics box if in QRZ Photo mode
            if (Properties.Settings.Default.MapAreaDisplayMode == 2)
            {
                LoadCurrentQRZPhotoToGraphicsBox();
            }

            if (qrzPhotoWindow != null)
            {
                SaveQrzPhotoWindowBounds(qrzPhotoWindow);
                qrzPhotoWindow.Close();
                qrzPhotoWindow = null;
            }
        }

        private void QueueClearQrzPhoto()
        {
            if (qrzPhotoClearQueued)
            {
                return;
            }

            qrzPhotoClearQueued = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                qrzPhotoClearQueued = false;
                ClearQrzPhoto();
            }), DispatcherPriority.Background);
        }

        private void SaveQrzPhotoWindowBounds(Window window)
        {
            if (window == null)
            {
                return;
            }

            var bounds = window.WindowState == WindowState.Normal
                ? new Rect(window.Left, window.Top, window.Width, window.Height)
                : window.RestoreBounds;

            if (!double.IsNaN(bounds.Left) && !double.IsInfinity(bounds.Left) &&
                !double.IsNaN(bounds.Top) && !double.IsInfinity(bounds.Top))
            {
                qrzPhotoLeft = bounds.Left;
                qrzPhotoTop = bounds.Top;
            }

            if (!double.IsNaN(bounds.Width) && !double.IsInfinity(bounds.Width) &&
                !double.IsNaN(bounds.Height) && !double.IsInfinity(bounds.Height))
            {
                qrzPhotoWidth = bounds.Width;
                qrzPhotoHeight = bounds.Height;
            }

            PersistQrzPhotoWindowBoundsToDisk();
        }

        // Now stored in Properties.Settings (it used to be a "left|top|width|height" text file) so a
        // profile captures the QRZ Photo window's placement too. NaN means "never saved".
        private void LoadQrzPhotoWindowBoundsFromDisk()
        {
            try
            {
                var s = Properties.Settings.Default;
                if (double.IsNaN(s.QrzPhotoWindowLeft) || double.IsNaN(s.QrzPhotoWindowTop) ||
                    double.IsNaN(s.QrzPhotoWindowWidth) || double.IsNaN(s.QrzPhotoWindowHeight))
                    return;

                qrzPhotoLeft = s.QrzPhotoWindowLeft;
                qrzPhotoTop = s.QrzPhotoWindowTop;
                qrzPhotoWidth = s.QrzPhotoWindowWidth;
                qrzPhotoHeight = s.QrzPhotoWindowHeight;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void PersistQrzPhotoWindowBoundsToDisk()
        {
            try
            {
                if (!qrzPhotoLeft.HasValue || !qrzPhotoTop.HasValue || !qrzPhotoWidth.HasValue || !qrzPhotoHeight.HasValue)
                {
                    return;
                }

                var s = Properties.Settings.Default;
                // NOTHING MOVED, NOTHING WRITTEN. This runs every time the photo window closes - which
                // is after every saved QSO that had a photo - and writing the settings file costs real
                // time on the window's thread while the form is being cleared.
                if (s.QrzPhotoWindowLeft == qrzPhotoLeft.Value && s.QrzPhotoWindowTop == qrzPhotoTop.Value
                    && s.QrzPhotoWindowWidth == qrzPhotoWidth.Value && s.QrzPhotoWindowHeight == qrzPhotoHeight.Value)
                    return;
                s.QrzPhotoWindowLeft = qrzPhotoLeft.Value;
                s.QrzPhotoWindowTop = qrzPhotoTop.Value;
                s.QrzPhotoWindowWidth = qrzPhotoWidth.Value;
                s.QrzPhotoWindowHeight = qrzPhotoHeight.Value;
                s.Save();
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE WINDOW OPENS ONLY WHEN ITS PHOTO IS IN MEMORY (his wish, 2026-12-13). It used to open white and
        // wait there for the download, which made the photo feel slow. Downloaded and decoded first, off the
        // window's thread; a window that is open already keeps its picture until the new one is ready.
        private async void ShowQrzPhotoWindow(string imageUrl)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(imageUrl))
                {
                    ClearQrzPhoto();
                    return;
                }

                BitmapImage photo = await Task.Run(() => LoadQrzPhotoAsync(imageUrl));

                // Meanwhile the callsign was changed or cleared, or the photo went into the picture area.
                if (currentQrzImageUrl != imageUrl || QrzPhotoFitsInBox || !IsVisible) return;

                if (photo == null)
                {
                    // no photo to show: no window, and not the last station's photo either
                    if (qrzPhotoWindow != null) qrzPhotoWindow.Close();      // its Closed handler nulls it
                    return;
                }

                OpenQrzPhotoWindow(photo);
                Log.Warn("QRZ photo window shown " + _sinceCallsignTyped.ElapsedMilliseconds + " ms after the last key");
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The photo at full size, ready to be shown; null = it could not be downloaded or is not a picture.
        private static async Task<BitmapImage> LoadQrzPhotoAsync(string url)
        {
            byte[] data = await Helper.DownloadImageBytesAsync(url).ConfigureAwait(false);
            if (data == null || data.Length == 0) return null;
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = new MemoryStream(data);
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        private void OpenQrzPhotoWindow(BitmapImage photo)
        {
            if (qrzPhotoWindow == null)
            {
                qrzPhotoWindow = new QRZPhotoWindow();
                ApplyAlwaysOnTop();   // Options > User Interface > Always on top
                // Owner alone keeps the photo above the MAIN window, which is all it ever needed.
                // It used to be Topmost as well, which put it above every OTHER window too - the
                // Channels window could not be raised over it by clicking, and its custom title bar
                // stayed buried underneath where there was nothing left to drag.
                qrzPhotoWindow.Owner = this;
                qrzPhotoWindow.Closed += (sender, args) =>
                {
                    SaveQrzPhotoWindowBounds(qrzPhotoWindow);
                    qrzPhotoWindow = null;
                };

                if (qrzPhotoWidth.HasValue && qrzPhotoHeight.HasValue)
                {
                    qrzPhotoWindow.Width = qrzPhotoWidth.Value;
                    qrzPhotoWindow.Height = qrzPhotoHeight.Value;
                }

                if (qrzPhotoLeft.HasValue && qrzPhotoTop.HasValue)
                {
                    qrzPhotoWindow.Left = qrzPhotoLeft.Value;
                    qrzPhotoWindow.Top = qrzPhotoTop.Value;
                }
                else
                {
                    qrzPhotoWindow.Left = Left + Width - qrzPhotoWindow.Width;
                    qrzPhotoWindow.Top = Top + Height - qrzPhotoWindow.Height;
                }

                qrzPhotoWindow.SetPhoto(photo);
                qrzPhotoWindow.ShowWhenPainted();
                return;
            }

            qrzPhotoWindow.SetPhoto(photo);
        }
    }
}

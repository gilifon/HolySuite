using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Media;


namespace HolyLogger.ToolsUserControls
{
    /// <summary>A cluster spot with coordinates and radio data for map display.</summary>
    public struct ClusterSpotInfo
    {
        public double Lat;
        public double Lon;
        public double? SpotterLat;
        public double? SpotterLon;
        public string Callsign;
        public string Freq;   // e.g. "14.025"
        public string Mode;   // e.g. "CW"
        public string Color;  // e.g. "#DC2828"
        public string Band;   // e.g. "40"
        public bool IsOnFrequency;   // spot is on the radio's current frequency -> highlighted dot
    }

    /// <summary>Exposes methods callable from JavaScript via window.external</summary>
    [ComVisible(true)]
    public class MapScriptHelper
    {
        private readonly MapUserControl _owner;
        public MapScriptHelper(MapUserControl owner) { _owner = owner; }

        public void SetRadius(string km)
        {
            if (int.TryParse(km, out int radiusKm))
                _owner.RaiseRadiusChanged(radiusKm);
        }

        public void ToggleProjection()
        {
            _owner.ToggleProjection();
        }

        public void SetAutoZoom(string active)
        {
            bool isActive = active == "1";
            Properties.Settings.Default.MapAutoZoom = isActive;
            Properties.Settings.Default.Save();
        }

        // The yellow circle was let go here, or a direction of the station was clicked: the order to turn the antenna.
        public void RotorDragged(string azimuth)
        {
            double az;
            if (double.TryParse(azimuth, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out az))
                RotatorLink.TurnTo(az, true);
        }

        // The red STOP button.
        public void RotorStop()
        {
            RotatorLink.StopTurning();
        }

        public void TuneToSpot(string freq, string mode)
        {
            _owner.RaiseSpotTuneRequested(freq, mode);
        }

        // Called from JS when the mouse enters/leaves a station's dot on the map, so the matching
        // cluster-list row can be highlighted.
        public void SpotHovered(string callsign)
        {
            _owner.RaiseSpotHovered(callsign);
        }

        public void SpotHoverEnd()
        {
            _owner.RaiseSpotHoverEnded();
        }

        // The pin in the map's corner: pin the map window onto the main window, or let it float.
        public void TogglePin()
        {
            _owner.RaisePinToggleRequested();
        }

        // The page says it has been painted - see MapUserControl.AskPageToSayWhenPainted.
        public void PagePainted(string ticket)
        {
            _owner.RaisePagePainted(ticket);
        }

        // Right-click on the area around the polar globe: choose its color.
        public void PickBackground()
        {
            _owner.RaiseBackgroundPickRequested();
        }
    }

    public partial class MapUserControl : UserControl
    {
        private readonly string _tempMapFile;
        private int _currentRadiusKm = 1000;

        // The flat (Leaflet) map's radius choices. It stops at 15000: that already shows the whole
        // world, so a 20000 option changed nothing. The polar map keeps 20000 - it can show it.
        private const int FlatMapMaxRadiusKm = 15000;
        private static readonly int[] FlatMapRadii = { 100, 250, 500, 1000, 2000, 3500, 5000, 7500, 10000, 15000 };
        private double _currentLat, _currentLon;
        private double? _currentAzimuth, _currentHomeLat, _currentHomeLon;
        private double? _currentSpotterLat, _currentSpotterLon;  // spotter of the selected cluster spot (for the DE button)
        private bool _isPolar;
        // THE 4X MAP: the flat map, held on the whole of Israel. Never true together with _isPolar.
        private bool _is4X;
        private bool _isClusterMode;
        private System.Collections.Generic.List<ClusterSpotInfo> _clusterSpots;
        private double _clusterHomeLat, _clusterHomeLon;
        private bool _clusterMapLoaded;
        private string _spotsShown;     // what the spots page was last given; null = not known
        // THE ROUND SPOTS PAGE IS THE PAGE IN THE BROWSER - even while it shows a DX station
        // (_isClusterMode is false then, as for any DX map). See TryShowDxOnSpotsPage.
        private bool _polarSpotsPageUp;
        private bool _dxOnSpotsPage;
        // For the polar home/DX map: once it has loaded with a given home, later DX-only changes
        // (typing/clearing the DX callsign) are pushed via JS (updateDx) instead of a full reload,
        // so the embedded d3 isn't re-parsed and the countries aren't rebuilt (keeps F9 fast).
        private bool _homeMapLoaded;
        private double? _renderedHomeLat, _renderedHomeLon;

        public bool IsClusterMode => _isClusterMode;

        public event Action<int> RadiusChanged;
        public event Action<string, string> SpotTuneRequested;
        public event Action<string> SpotHovered;
        public event Action SpotHoverEnded;

        // The map's JavaScript reports radius changes (wheel/dropdown) here. Keep _currentRadiusKm
        // in sync so the next ShowClusterSpots does NOT see a radius change and trigger a full
        // re-render — that re-render would recenter the map on home and lose a view the user has
        // dragged/zoomed to. The JS already rescaled the view itself.
        internal void RaiseRadiusChanged(int km) { _currentRadiusKm = km; RadiusChanged?.Invoke(km); }
        internal void RaiseSpotTuneRequested(string freq, string mode) => SpotTuneRequested?.Invoke(freq, mode);
        internal void RaiseSpotHovered(string callsign) => SpotHovered?.Invoke(callsign);
        internal void RaiseSpotHoverEnded() => SpotHoverEnded?.Invoke();

        // THE PIN. The map lives in its own window; the pin is drawn by this control - in the page's
        // corner, and on the "set My Locator" notice - because a pinned window has no title bar to
        // carry it. The window answers the click and tells this control the new state.
        public event Action PinToggleRequested;
        internal void RaisePinToggleRequested() => PinToggleRequested?.Invoke();

        // THE COLOR AROUND THE POLAR GLOBE: the "MapBg" color of the current scheme. Written into the
        // page when it is built, and changed on the loaded page in place, so the view the operator
        // dragged or zoomed to is kept.
        public event Action BackgroundPickRequested;
        internal void RaiseBackgroundPickRequested() => BackgroundPickRequested?.Invoke();

        private static string BackgroundHex
        {
            get
            {
                var c = ThemeManager.Color("MapBg");
                return string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
            }
        }

        // The menu pointer as a file beside the map's page: the old Internet Explorer control takes a
        // pointer only from a file. Empty when it could not be written - the map then keeps the arrow.
        private static string _menuPointerUrl;
        private static string MenuPointerUrl
        {
            get
            {
                if (_menuPointerUrl != null) return _menuPointerUrl;
                _menuPointerUrl = string.Empty;
                try
                {
                    string file = Path.Combine(Path.GetTempPath(), "holylogger_menu_pointer.cur");
                    var info = System.Windows.Application.GetResourceStream(
                        new Uri("pack://application:,,,/HolyLogger;component/Images/menu-pointer.cur"));
                    using (var from = info.Stream)
                    using (var to = File.Create(file)) from.CopyTo(to);
                    _menuPointerUrl = new Uri(file).AbsoluteUri.Replace("'", "%27");
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                return _menuPointerUrl;
            }
        }

        public void ApplyBackground()
        {
            if (!_isPolar) return;
            try
            {
                if (MapBrowser.Document == null) return;
                MapBrowser.InvokeScript("eval", new object[] { @"
(function() {
    if (!document.body || typeof mapR === 'undefined') return;
    document.documentElement.style.background = '" + BackgroundHex + @"';
    document.body.style.background = '" + BackgroundHex + @"';
    document.oncontextmenu = function(e) {
        e = e || window.event;
        var dx = e.clientX - cx, dy = e.clientY - cy;
        if (dx * dx + dy * dy <= mapR * mapR) return true;
        try { window.external.PickBackground(); } catch(x) {}
        return false;
    };

    // THE MENU POINTER over that area, as on everything else that answers a right-click (see
    // RightClickHint; his request, 2026-12-20). Set up once per page.
    // A style rule, not switched while the mouse moves: Internet Explorer shows a switched pointer only
    // when the mouse reaches the next thing on the page (measured). The round map keeps the plain arrow.
    if (document.getElementById('hl-menu-pointer') || !'" + MenuPointerUrl + @"') return;
    var st = document.createElement('style');
    st.id = 'hl-menu-pointer';
    st.innerHTML = ""html, body, #polar-svg { cursor:url('" + MenuPointerUrl + @"'), default; } #polar-svg * { cursor:default; }"";
    document.head.appendChild(st);
})();
" });
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private bool _isPinned;
        public bool IsPinned
        {
            get { return _isPinned; }
            set { _isPinned = value; UpdatePinButton(); }
        }

        private void PlaceholderPinBtn_Click(object sender, System.Windows.RoutedEventArgs e) => RaisePinToggleRequested();

        // Floating, the window draws the frame (thick enough to grab and resize by); pinned, the map
        // wears its own thin frame again, as it did when it was part of the main window.
        public void ShowOwnFrame(bool show)
        {
            MapFrame.BorderThickness = show ? new System.Windows.Thickness(3, 3, 3, 0) : new System.Windows.Thickness(0);
        }

        // Segoe MDL2 glyphs, the same two My Favorite Channels uses: the upright pin (E840) when held
        // in place, the angled one (E718) when it can be pinned.
        private const string PinnedGlyph = "";
        private const string UnpinnedGlyph = "";
        private const string PinnedTip = "Pinned onto the main window. Click to let the map float.";
        private const string UnpinnedTip = "Click to pin the map onto the main window.";

        private void UpdatePinButton()
        {
            PlaceholderPinBtn.Content = _isPinned ? PinnedGlyph : UnpinnedGlyph;
            PlaceholderPinBtn.ToolTip = _isPinned ? PinnedTip : UnpinnedTip;
            InjectPinButton();
        }

        // Adds the pin to whichever of the four map pages is loaded, in the top right corner, and moves
        // the Polar/Flat button along to make room. Added from here rather than written into each page
        // so the four cannot drift apart. Runs again after every page load.
        private void InjectPinButton()
        {
            try
            {
                if (MapBrowser.Document == null) return;
                string glyph = _isPinned ? "&#xE840;" : "&#xE718;";
                string tip = _isPinned ? PinnedTip : UnpinnedTip;
                string bg = _isPinned ? "#1565C0" : "#9FCBF5";
                string fg = _isPinned ? "#FFFFFF" : "#333333";
                MapBrowser.InvokeScript("eval", new object[] { @"
(function() {
    if (!document.body) return;
    var b = document.getElementById('hl-pin-btn');
    if (!b) {
        b = document.createElement('button');
        b.id = 'hl-pin-btn';
        b.onclick = function() { try { window.external.TogglePin(); } catch(e) {} };
        document.body.appendChild(b);
    }
    var st = b.style;
    st.position = 'absolute'; st.top = '0px'; st.right = '0px'; st.zIndex = '1001';
    st.width = '28px'; st.height = '24px'; st.padding = '0'; st.cursor = 'pointer';
    st.border = '1px solid #4B76A0'; st.borderRadius = '10px';
    st.fontFamily = 'Segoe MDL2 Assets'; st.fontSize = '16px';
    st.background = '" + bg + @"'; st.color = '" + fg + @"';
    b.innerHTML = '" + glyph + @"';
    b.title = '" + tip.Replace("'", "'") + @"';
    var p = document.getElementById('proj-btn');
    if (p) p.style.right = '30px';
})();
" });
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // WHERE THE ANTENNA LOOKS (his idea, 2026-12-23): a line on the Polar map from home in the
        // rotator's direction, always there while a rotator is set up and answers - see RotatorLink.
        // No rotator chosen in Options, or no answer from it: no line and no number.
        //
        // Home is in the middle of this map, so a direction is a straight line. THE GLOBE IS NOT MADE
        // SMALLER FOR IT (his word).
        //
        // THE YELLOW CIRCLE IS SOMETHING ELSE (his words, 2026-12-24): it lies on the globe's edge where the operator
        // WANTS the antenna. Dragged, or sent to a typed callsign, it is the order to turn; the line then comes
        // after it. With nothing wanted it rests at the line. STOP is there only while the antenna turns, in the free corner on the left: under the
        // antenna's number, on the right, it would lie on the globe.
        // With the map moved off home the straight line would be wrong, so the great circle is drawn
        // instead, inside the globe only.
        //
        // Added from here, like the pin, so the two Polar pages cannot drift apart. The page redraws
        // its line and dots by drawOverlays - for a drag, a zoom, a new size - so the line rides on it.
        //
        // HOW FAR THE ANTENNA STILL HAS TO TURN (his idea, 2026-12-23): with a station typed, a second line
        // in the station's direction out to the edge, and an arc along the outside of the globe from it to
        // the antenna's line. The arc shrinks as the antenna turns and is gone when it looks at the station,
        // by the short path or the long one (within 3 degrees: a rotator does not stop on the exact degree). It goes the way the antenna can go:
        // never across the limited azimuth, marked by a short red bar - so it can be longer than half a turn.
        // The page leaves 4 pixels round the globe, so the arc lies on the edge and fills them.
        // Only with the map centred on home - elsewhere the edge of the globe is not a compass.
        public void ShowRotorLine()
        {
            if (!_isPolar) return;
            try
            {
                if (MapBrowser.Document == null) return;
                MapBrowser.InvokeScript("eval", new object[] { RotorLineScript(RotatorLink.Azimuth, RotatorLink.Goal, RotatorLink.Limit, RotatorLink.Turning, RotatorLink.Trouble, RotatorLink.Troubles) });
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        internal static string RotorLineScript(double? azimuth, double? goal, int limit, bool turning, string trouble, int troubles)
        {
            Func<double?, string> number = d => d.HasValue ? d.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "null";
            return @"
(function() {
    if (typeof drawOverlays !== 'function' || typeof projection === 'undefined') return;
    window.hlRotorStop = " + limit + @";
    window.hlRotorAz = " + number(azimuth) + @";
    if (window.hlRotorAz === null) window.hlRotorDragging = false;
    if (!window.hlRotorDragging) window.hlRotorGoal = " + number(goal) + @";      // the hand is stronger
    // A TURN THAT WENT WRONG is told on the map, once, until it is clicked away or 20 seconds have passed.
    // A page loaded later does not tell an old one again: it only takes note of its number.
    var told = " + troubles + @";
    if (window.hlRotorTold === undefined) window.hlRotorTold = told;
    if (told !== window.hlRotorTold) {
        window.hlRotorTold = told;
        var old = document.getElementById('hl-rotor-note');
        if (old) old.parentNode.removeChild(old);
        var note = document.createElement('div'), ns = note.style;
        note.id = 'hl-rotor-note';
        note.appendChild(document.createTextNode('" + trouble + @"'));
        ns.position = 'absolute'; ns.left = '10%'; ns.right = '10%'; ns.top = '35%'; ns.zIndex = '1600'; ns.padding = '10px';
        ns.background = '#FFF7E8'; ns.color = '#222222'; ns.border = '3px solid #D7263D'; ns.borderRadius = '8px';
        ns.font = 'bold 16px/21px sans-serif'; ns.textAlign = 'center'; ns.cursor = 'pointer';
        var away = function() { if (note.parentNode) note.parentNode.removeChild(note); };
        note.onclick = away; setTimeout(away, 20000);
        document.body.appendChild(note);
    }
    var stop = document.getElementById('hl-rotor-stop');
    if (!stop) {
        stop = document.createElement('button');
        stop.id = 'hl-rotor-stop'; stop.innerHTML = 'STOP'; stop.title = 'Stop the antenna now';
        stop.onclick = function() { try { window.external.RotorStop(); } catch (e3) {} };
        var ss = stop.style;
        ss.position = 'absolute'; ss.top = '40px'; ss.left = '2px'; ss.zIndex = '1000'; ss.padding = '0 2px'; ss.height = '21px';
        ss.background = '#D50000'; ss.color = '#ffffff'; ss.border = '1px solid #222222'; ss.borderRadius = '6px';
        ss.font = 'bold 16px/18px sans-serif'; ss.cursor = 'pointer';
        document.body.appendChild(stop);
    }
    stop.style.display = window.hlRotorAz !== null && " + (turning ? "true" : "false") + @" ? 'block' : 'none';
    // THE SAME DIRECTION IN NUMBERS, just under the icons, where 'AZ --' was (his place for it), in the line's yellow.
    var box = document.getElementById('hl-rotor-az');
    if (!box) {
        box = document.createElement('div');
        box.id = 'hl-rotor-az';
        box.title = 'Where your antenna looks now';
        var bs = box.style;
        bs.position = 'absolute'; bs.top = '29px'; bs.right = '2px'; bs.zIndex = '1000';
        bs.background = '#FFD600'; bs.color = '#222222'; bs.border = '1px solid #222222'; bs.borderRadius = '8px';
        // Two short lines: on one line it lay on the globe (his picture, 2026-12-23).
        bs.padding = '0 2px'; bs.font = 'bold 16px/16px sans-serif'; bs.textAlign = 'center'; bs.whiteSpace = 'nowrap'; bs.cursor = 'default';
        document.body.appendChild(box);
    }
    window.hlRotorNumber = function() {
        box.style.display = window.hlRotorAz === null ? 'none' : 'block';
        if (window.hlRotorAz !== null) box.innerHTML = 'Ant<br>' + (Math.round(window.hlRotorAz) % 360) + '&deg;';
    };
    window.hlRotorNumber();
    if (!window.hlRotorDraw) {
        // DRAGGING THE YELLOW CIRCLE: only the circle follows the mouse. Let go, and the antenna is ordered there.
        //
        // THE LIMITED AZIMUTH IS NEVER PASSED. A direction is counted from the middle of the rotator's turn,
        // -180 to +180; hand counts on past the ends, the circle waits at the end until the hand is back.
        // Exactly at the limit both ends are the same direction: side remembers which one it is, and when
        // that is not known the first move tells. The circle itself stops at 178 - see RotatorTurn.End.
        var hand = 0, last = 0, side = 0, moved = false;
        function turn(d) { return ((d % 360) + 540) % 360 - 180; }          // the short way, -180 to 180
        window.hlRotorPlace = function(az) {
            var p = turn(az - window.hlRotorStop - 180);
            return Math.abs(p) > 179.5 ? (side || 1) * 180 : p;
        };
        var follow = function(e) {
            var now = Math.atan2(e.clientX - cx, cy - e.clientY) * 180 / Math.PI, d = turn(now - last);
            if (!d) return;
            if (Math.abs(hand) >= 179.5 && !side) hand = d > 0 ? -180 : 180;
            last = now; hand += d; moved = true;
            var p = Math.max(-178, Math.min(178, hand));
            side = p >= 178 ? 1 : p <= -178 ? -1 : 0;
            window.hlRotorGoal = (Math.round(window.hlRotorStop + 180 + p) + 720) % 360;
            window.hlRotorDraw();
        };
        var letGo = function() {
            if (!window.hlRotorDragging) return;
            window.hlRotorDragging = false;
            window.hlRotorDraw();                 // the number beside the circle goes away
            if (moved) try { window.external.RotorDragged(String(window.hlRotorGoal)); } catch (e1) {}
        };
        // The yellow circle lies on a sheet of its own above the boxes in the corners, or a box would cover it and
        // take the mouse. The sheet itself lets every click through.
        var sheet = d3.select('body').append('svg').style('position', 'absolute').style('top', '0').style('left', '0')
            .style('width', '100%').style('height', '100%').style('z-index', '1500').style('pointer-events', 'none');
        var rounds = sheet.append('g').style('pointer-events', 'none');
        // THE THING PRESSED IS NEVER REDRAWN: an unseen ring, a little wider than the circle, only moved. With a
        // ring made anew at every move the drag did nothing under a real mouse, though it passed with sent mouse
        // messages (2026-12-23). For the same reason nothing here asks whether the button is still down: the
        // map's own dragging, which works, does not either - Internet Explorer reports the release outside too.
        window.hlRotorGrip = sheet.append('circle').attr('r', 14).attr('fill', '#ffffff').attr('fill-opacity', 0)
            .style('pointer-events', 'all').style('cursor', 'pointer').style('display', 'none')
            .on('mousedown', function() {
                var e = d3.event;
                if (e.button || window.hlRotorAz === null) return;
                e.preventDefault(); e.stopPropagation();      // or the map would be dragged too
                last = window.hlRotorGoal === null ? window.hlRotorAz : window.hlRotorGoal;
                side = 0; moved = false; hand = window.hlRotorPlace(last);
                window.hlRotorDragging = true;
                window.hlRotorDraw();
            });
        window.addEventListener('mousemove', function(e) {
            if (!window.hlRotorDragging) return;
            e.preventDefault(); follow(e);
        }, true);
        window.addEventListener('mouseup', letGo, true);
        var g = svg.append('g').attr('id', 'hl-rotor').style('pointer-events', 'none');
        window.hlRotorDraw = function() {
            g.selectAll('*').remove(); rounds.selectAll('*').remove();
            g.node().parentNode.appendChild(g.node());   // over the red distance ring, which is drawn anew too
            var az = window.hlRotorAz;
            if (az === null) {
                window.hlRotorGrip.style('display', 'none');
                var gone = document.getElementById('az-only');
                if (gone && gone.getElementsByTagName('button').length) {      // plain numbers again
                    var was = gone.textContent.match(/\d+/g);
                    gone.innerHTML = 'AZ ' + was[0] + '&deg;<br>(' + was[1] + '&deg;)';
                    gone.style.padding = gone.style.background = '';
                }
                return;
            }
            var a = az * Math.PI / 180, d, clip = null;
            function stroke(d, color, width, cap, clip) {
                // On a dark edge: seen on the sea, on every country colour and on the area around.
                var under = [['#222222', width + (cap === 'butt' ? 2 : 3)], [color, width]];
                for (var i = 0; i < under.length; i++) {
                    var p = g.append('path').attr('d', d).attr('fill', 'none').attr('stroke', under[i][0])
                        .attr('stroke-width', under[i][1]).attr('stroke-linecap', cap);
                    if (clip) p.attr('clip-path', clip);
                }
            }
            // THE CIRCLES TOUCH THE GLOBE FROM OUTSIDE, always, whatever else is on the map (his words, 2026-12-23).
            // Only the window's own edge holds them back: it is 4 pixels past the globe straight up, down and
            // sideways, so there they slide in over the edge, just enough to be whole.
            function edgeAt(sx, sy) {
                return Math.min(mapR + 9, (W / 2 - 9) / Math.max(Math.abs(sx), 1e-9), (H / 2 - 9) / Math.max(Math.abs(sy), 1e-9));
            }
            // The typed station: dxNow on the spots page, dxLat / dxLon on the DX page.
            var to = typeof dxNow !== 'undefined' ? (dxNow ? dxNow.at : null)
                   : (typeof hasDxReference !== 'undefined' && hasDxReference ? [dxLon, dxLat] : null);
            if (Math.abs(viewCenterLat - centerLat) < 1e-6 && Math.abs(viewCenterLon - centerLon) < 1e-6) {
                var sx = Math.sin(a), sy = -Math.cos(a);
                var st = window.hlRotorStop * Math.PI / 180, bx = Math.sin(st), by = -Math.cos(st);
                stroke('M' + (cx + (mapR - 10) * bx) + ',' + (cy + (mapR - 10) * by) + 'L' + (cx + (mapR + 4) * bx) + ',' + (cy + (mapR + 4) * by), '#E00000', 4, 'butt');
                d = 'M' + cx + ',' + cy + 'L' + (cx + mapR * sx) + ',' + (cy + mapR * sy);
                if (to) {
                    var q = Math.PI / 180, la1 = centerLat * q, la2 = to[1] * q, dl = (to[0] - centerLon) * q;
                    var s = Math.atan2(Math.sin(dl) * Math.cos(la2),
                                       Math.cos(la1) * Math.sin(la2) - Math.sin(la1) * Math.cos(la2) * Math.cos(dl));
                    var at = window.hlRotorPlace(az), there = ((s / q - window.hlRotorStop - 180) % 360 + 540) % 360 - 180;
                    if (Math.abs(there) > 179.5) there = at < 0 ? -180 : 180;
                    var left = at - there;
                    var R = mapR + 1, far = edgeAt(Math.sin(s), -Math.cos(s));
                    stroke('M' + cx + ',' + cy + 'L' + (cx + far * Math.sin(s)) + ',' + (cy - far * Math.cos(s)), '#FF2FB3', 2, 'round');
                    // Looking at the station the LONG WAY ROUND is there too (his words, 2026-12-24): no arc. Only passing
                    // that direction on the way to another keeps it, or it would blink.
                    var goes = window.hlRotorGoal === null ? az : window.hlRotorGoal;
                    var longWay = Math.abs(turn(az - s / q - 180)) <= 3 && Math.abs(turn(goes - s / q - 180)) <= 3;
                    if (Math.abs(left) > 3 && !longWay)
                        stroke('M' + (cx + R * Math.sin(s)) + ',' + (cy - R * Math.cos(s)) + 'A' + R + ',' + R + ' 0 ' + (Math.abs(left) > 180 ? 1 : 0) + ' '
                            + (left > 0 ? 1 : 0) + ' ' + (cx + R * sx) + ',' + (cy + R * sy), '#FF2FB3', 5, 'butt');
                    // The same circle as the antenna's, at the station's end - but under the boxes: it hid a digit of the Ant number.
                    g.append('circle').attr('class', 'hl-rotor-station').attr('cx', cx + far * Math.sin(s)).attr('cy', cy - far * Math.cos(s))
                        .attr('r', 8).attr('fill', '#FF2FB3').attr('stroke', '#222222').attr('stroke-width', 1.5);
                }
            } else {
                var r = Math.PI / 180, la = centerLat * r, pts = [];
                for (var k = 0; k <= 179; k++) {
                    var c = k * r;
                    var lat = Math.asin(Math.max(-1, Math.min(1, Math.sin(la) * Math.cos(c) + Math.cos(la) * Math.sin(c) * Math.cos(a))));
                    var lon = centerLon * r + Math.atan2(Math.sin(a) * Math.sin(c) * Math.cos(la), Math.cos(c) - Math.sin(la) * Math.sin(lat));
                    pts.push([lon / r, lat / r]);
                }
                d = path({ type: 'LineString', coordinates: pts });
                clip = 'url(#globe-clip)';
            }
            var want = (window.hlRotorGoal === null ? az : window.hlRotorGoal) * Math.PI / 180;
            var wx = Math.sin(want), wy = -Math.cos(want), out = edgeAt(wx, wy);
            // A BROKEN YELLOW LINE FROM HOME TO THE CIRCLE (his request, 2026-12-24): what the antenna is dragged to is
            // seen on the map itself. Under the antenna's own line, which covers it on arrival.
            if (!clip) {
                var way = 'M' + cx + ',' + cy + 'L' + (cx + out * wx) + ',' + (cy + out * wy);
                g.append('path').attr('d', way).attr('stroke', '#222222').attr('stroke-width', 5).attr('stroke-dasharray', '11,7');
                g.append('path').attr('d', way).attr('stroke', '#FFD600').attr('stroke-width', 3).attr('stroke-dasharray', '9,9').attr('stroke-dashoffset', -1);
            }
            stroke(d, '#FFD600', 3, 'round', clip);
            var grip = window.hlRotorGrip;
            grip.style('display', clip ? 'none' : null);
            if (!clip) {
                rounds.append('circle').attr('class', 'hl-rotor-handle').attr('cx', cx + out * wx).attr('cy', cy + out * wy)
                    .attr('r', 8).attr('fill', '#FFD600').attr('stroke', '#222222').attr('stroke-width', 1.5);
                grip.attr('cx', cx + out * wx).attr('cy', cy + out * wy);
                // THE DIRECTION IN NUMBERS, BESIDE THE CIRCLE, WHILE IT IS IN THE HAND (his request, 2026-12-24): drag until
                // it says 267 and let go. On the map's side of the circle, so it is always whole.
                if (window.hlRotorDragging) {
                    var tx = cx + (out - 42) * wx, ty = cy + (out - 32) * wy;
                    rounds.append('rect').attr('x', tx - 24).attr('y', ty - 13).attr('width', 48).attr('height', 26).attr('rx', 6)
                        .attr('fill', '#FFD600').attr('stroke', '#222222').attr('stroke-width', 1.5);
                    rounds.append('text').attr('id', 'hl-rotor-hand').attr('x', tx + 2).attr('y', ty + 6.5).attr('text-anchor', 'middle')
                        .style('font', 'bold 18px sans-serif').attr('fill', '#222222')
                        .text(Math.round(window.hlRotorGoal === null ? az : window.hlRotorGoal) % 360 + '\u00B0');
                }
            }
            // THE STATION'S TWO DIRECTIONS ARE BUTTONS (his request, 2026-12-24): a click on the short path or on the long
            // one turns the antenna there, Auto turn or not. Yellow like all that is the antenna's; without a
            // rotator that answers they are plain numbers. Made only when the page wrote them anew - this runs
            // at every reading, and a button changed between press and release would lose the click.
            var two = document.getElementById('az-only');
            if (two && to && !two.getElementsByTagName('button').length) {
                var numbers = (two.textContent || '').match(/\d+/g);
                if (numbers && numbers.length === 2) {
                    two.innerHTML = '';
                    for (var n = 0; n < 2; n++) (function(value, isLong) {
                        var b = document.createElement('button'), bs = b.style;
                        b.innerHTML = isLong ? '(' + value + '&deg;)' : 'AZ ' + value + '&deg;';
                        b.title = 'Turn the antenna to ' + value + '\u00B0, the ' + (isLong ? 'long' : 'short') + ' path';
                        bs.display = 'block'; bs.width = '100%'; bs.height = '21px'; bs.margin = isLong ? '2px 0 0 0' : '0'; bs.padding = '0 3px';
                        bs.border = '1px solid ' + (isLong ? '#FFD600' : '#222222'); bs.borderRadius = '6px';
                        bs.background = isLong ? '#000000' : '#FFD600'; bs.color = isLong ? '#FFD600' : '#222222';   // the long path is the reverse: yellow on black (his idea)
                        bs.font = 'bold 16px/18px sans-serif'; bs.whiteSpace = 'nowrap'; bs.cursor = 'pointer';
                        b.onclick = function() { try { window.external.RotorDragged(value); } catch (e4) {} };
                        two.appendChild(b);
                    })(numbers[n], n === 1);
                    two.style.padding = '2px'; two.style.background = 'none';
                }
            }
            // The circle lies over the corners: a box it would cover steps down below it - it hid a digit of the
            // antenna's number (210 read as 10) and half of STOP.
            function stepAside(id, home) {
                var el = document.getElementById(id); if (!el) return;
                var x = cx + out * wx, y = cy + out * wy;
                var hit = !clip && x + 10 > el.offsetLeft && x - 10 < el.offsetLeft + el.offsetWidth && y + 10 > home && y - 10 < home + el.offsetHeight;
                el.style.top = (hit ? Math.round(y + 11) : home) + 'px';
            }
            stepAside('hl-rotor-az', 29);
            // STOP is under the two directions when they are there.
            stepAside('hl-rotor-stop', two && to ? two.offsetTop + two.offsetHeight + 1 : 40);
            // The station's red dot again: the lines lie over the page's own.
            var dot = to && !clip ? projection(to) : null;
            if (dot && isFinite(dot[0]) && isFinite(dot[1]))
                g.append('circle').attr('cx', dot[0]).attr('cy', dot[1]).attr('r', 5).attr('fill', '#E53935').attr('stroke', '#ffffff').attr('stroke-width', 1).attr('clip-path', 'url(#globe-clip)');
        };
        var before = drawOverlays;
        window.drawOverlays = function() { before(); window.hlRotorDraw(); };
    }
    window.hlRotorDraw();
})();
";
        }

        public bool IsPolarProjection => _isPolar;
        public bool Is4X => _is4X;

        public void EnsureFlatProjection()
        {
            while (_isPolar || _is4X)
            {
                ToggleProjection();
            }
        }

        // THE 4X MAP. One fixed picture of Israel, whether a callsign is typed or not, and fully
        // offline: a real-looking map built into HolyLogger (MapAssetProvider.Israel4XScriptTag -
        // land, sea, hills, lakes, towns, rivers, borders and city names), never the online
        // street map. Typing a callsign only adds the line from home to a purple dot for the station,
        // the distance and the compass bearing - no pin, no zoom. The Home / DE / DX buttons, the radius list
        // and the radius circle are gone: they are about distances around the world.
        //
        // Made from the flat map pages (home/DX and cluster) rather than written as a page of its
        // own, so the line, the distance and the cluster spots stay the same code as on the flat map.
        private static string Make4X(string html)
        {
            html = html.Replace(
                "<button id='proj-btn' onclick='toggleProjection()' title='Switch to polar azimuthal map'>&#127757; Polar</button>",
                "<button id='proj-btn' onclick='toggleProjection()' title='Switch to flat map'>&#9974; Flat</button>");
            // No zoom animation: with a DX typed, the page's own animated zoom-to-DX finished AFTER
            // the Israel fit below and overrode it (measured: 500 km view instead of Israel).
            html = html.Replace("zoomSnap: 0 })", "zoomSnap: 0, zoomAnimation: false })")
                       .Replace("zoomSnap:0 })", "zoomSnap:0, zoomAnimation:false })");

            // Home/DX page: no online street map. Its line and dots are drawn by the 4X script below.
            html = html.Replace("L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 18 }).addTo(map);", "");
            // Cluster page: no day/night shading (its country shapes are taken off below).
            html = html.Replace("var showDayNight = true;", "var showDayNight = false;");

            string head = "<style>#bottom-ctrl, #dx-center-btn { display:none !important; } #compass-ctrl { display:flex !important; } #map { background:#AAD3DF !important; }"
                        + " .il4x-label { white-space:nowrap; font-family:Segoe UI, Tahoma, sans-serif; font-size:16px; color:#333;"
                        + " text-shadow:0 0 3px #fff, 0 0 3px #fff, 0 0 2px #fff; }"
                        // 14, not 16: his own exception to the size-16 rule, for the grid names only (2026-09-29).
                        + " .il4x-grid { white-space:nowrap; font-family:Segoe UI, Tahoma, sans-serif; font-size:14px; font-weight:bold; color:#666; opacity:0.8; }</style>\n"
                        + MapAssetProvider.Israel4XScriptTag + "\n";
            html = html.Replace("</head>", head + "</head>");
            const string fourX = @"
<script>
(function() {
    var IL = window.ISRAEL4X;
    if (IL) {
        // The cluster page's simple country shapes would sit on top of the map; take them off.
        map.eachLayer(function(l) { if (l instanceof L.GeoJSON) map.removeLayer(l); });
        // Its own panes: under the line, the dots and the spots; the names over them.
        map.createPane('il4x').style.zIndex = 250;
        var lp = map.createPane('il4xLabels'); lp.style.zIndex = 450; lp.style.pointerEvents = 'none';
        L.imageOverlay(IL.img, IL.bounds, { pane: 'il4x', interactive: false }).addTo(map);
        function draw(list, style) {
            style.pane = 'il4x'; style.interactive = false;
            for (var i = 0; i < list.length; i++) L.polyline(list[i], style).addTo(map);
        }
        draw(IL.rivers,   { color: '#6FAFD0', weight: 1.5, opacity: 0.9 });
        draw(IL.borders,  { color: '#8E5E9C', weight: 1.5, opacity: 0.8, dashArray: '6,3' });
        // MAIDENHEAD GRID SQUARES (KM72 and the like: 2 degrees wide, 1 high) over the whole picture,
        // each named in its top-left corner. Grey and light, so the map stays the map.
        var b = IL.bounds, A = 'ABCDEFGHIJKLMNOPQR';
        for (var gx = Math.ceil(b[0][1] / 2) * 2; gx <= b[1][1]; gx += 2)
            L.polyline([[b[0][0], gx], [b[1][0], gx]], { pane: 'il4x', interactive: false, color: '#555', weight: 1, opacity: 0.45 }).addTo(map);
        for (var gy = Math.ceil(b[0][0]); gy <= b[1][0]; gy += 1)
            L.polyline([[gy, b[0][1]], [gy, b[1][1]]], { pane: 'il4x', interactive: false, color: '#555', weight: 1, opacity: 0.45 }).addTo(map);
        var squares = [];
        for (var sx = Math.floor(b[0][1] / 2) * 2; sx < b[1][1]; sx += 2)
            for (var sy = Math.floor(b[0][0]); sy < b[1][0]; sy += 1) {
                var lx = sx + 180, ly = sy + 90;
                var name = A.charAt(Math.floor(lx / 20)) + A.charAt(Math.floor(ly / 10)) + Math.floor((lx % 20) / 2) + Math.floor(ly % 10);
                squares.push({ x: sx, y: sy, m: L.marker([sy + 1, sx], { pane: 'il4xLabels', interactive: false, keyboard: false,
                    icon: L.divIcon({ className: 'il4x-grid', html: name, iconSize: null, iconAnchor: [-3, -2] }) }).addTo(map) });
            }
        // A SQUARE CUT BY THE EDGE STILL SHOWS ITS NAME: each name sits in the top-left corner of the
        // part of its square that is in view (KM73 and KM83 have their own corners above the top edge).
        // A strip too thin or too narrow for the name shows none.
        window.placeGrid4X = function() {
            var v = map.getBounds();
            for (var i = 0; i < squares.length; i++) {
                var q = squares[i];
                var top = Math.min(q.y + 1, v.getNorth()), left = Math.max(q.x, v.getWest());
                var bottom = Math.max(q.y, v.getSouth()), right = Math.min(q.x + 2, v.getEast());
                var ok = top > bottom && right > left;
                if (ok) {
                    var p1 = map.latLngToContainerPoint([top, left]), p2 = map.latLngToContainerPoint([bottom, right]);
                    ok = (p2.y - p1.y) >= 22 && (p2.x - p1.x) >= 48;
                }
                if (ok) q.m.setLatLng([top, left]);
                var el = q.m.getElement ? q.m.getElement() : q.m._icon;
                if (el) el.style.display = ok ? '' : 'none';
            }
        };
        map.on('moveend zoomend resize', function() { window.placeGrid4X(); });
        var labels = [];
        for (var i = 0; i < IL.cities.length; i++) {
            var c = IL.cities[i];
            var dot = L.circleMarker([c[1], c[2]], { pane: 'il4x', interactive: false, radius: 2.5, color: '#fff', weight: 1, fillColor: '#444', fillOpacity: 1 }).addTo(map);
            var m = L.marker([c[1], c[2]], { pane: 'il4xLabels', interactive: false, keyboard: false,
                icon: L.divIcon({ className: 'il4x-label', html: c[0], iconSize: null, iconAnchor: [-5, 11] }) }).addTo(map);
            labels.push({ el: m.getElement ? m.getElement() : m._icon, dot: dot, rank: c[3] });
        }
        labels.sort(function(a, b) { return a.rank - b.rank; });
        // NAMES NEVER OVERLAP: the more important city keeps its name, one that would cover it is
        // hidden - and its dot with it, so no dot is left without a name.
        window.declutter4X = function() {
            // The square names come first: a city name that would cover one is hidden.
            var kept = [];
            for (var g = 0; g < squares.length; g++) {
                var ge = squares[g].m.getElement ? squares[g].m.getElement() : squares[g].m._icon;
                if (ge && ge.style.display !== 'none') kept.push(ge.getBoundingClientRect());
            }
            function hits(r) {
                for (var j = 0; j < kept.length; j++) {
                    var k = kept[j];
                    if (!(r.right + 4 < k.left || r.left - 4 > k.right || r.bottom < k.top || r.top > k.bottom)) return true;
                }
                return false;
            }
            for (var i = 0; i < labels.length; i++) {
                var el = labels[i].el; if (!el) continue;
                el.style.display = '';
                // Right of its dot first; if covered there, left of it, then under it, then over it
                // (Jerusalem has KM81 on its right and KM71 on its left).
                if (el._ml === undefined) { el._ml = el.style.marginLeft; el._mt = el.style.marginTop; }
                el.style.marginLeft = el._ml; el.style.marginTop = el._mt;
                var r = el.getBoundingClientRect(), w = r.width, hit = hits(r);
                // Only the big five get the other places; the rest would crowd the map.
                var tries = labels[i].rank <= 2 ? [[-(w + 5), 0], [-(w / 2), 14], [-(w / 2), -36]] : [];
                for (var t = 0; hit && t < tries.length; t++) {
                    el.style.marginLeft = tries[t][0] + 'px';
                    el.style.marginTop = (parseFloat(el._mt) || 0) + tries[t][1] + 'px';
                    r = el.getBoundingClientRect();
                    hit = hits(r);
                }
                if (hit) el.style.display = 'none'; else kept.push(r);
                labels[i].dot.setStyle(hit ? { opacity: 0, fillOpacity: 0 } : { opacity: 1, fillOpacity: 1 });
            }
        };
        map.on('zoomend moveend resize', function() { window.declutter4X(); });
    }
    // THE LINE, THE DOTS, THE COMPASS AND THE DISTANCE are drawn here rather than by the page, so a
    // new grid moves them in place (updateDx, called by TryUpdateDxViaJs) - reloading the page held
    // the window for up to a second while he typed the grid. On BOTH 4X pages: the spots page too,
    // so a station typed while the spots are showing does not swap the page either.
    if (typeof gcArcPoints === 'function') {
        var own = typeof operatorLat !== 'undefined';   // the home/DX page (the spots page has none)
        if (own) map.eachLayer(function(l) {
            var p = l.options && l.options.pane;
            if (p !== 'il4x' && p !== 'il4xLabels' && (l instanceof L.Marker || l instanceof L.Polyline)) map.removeLayer(l);
        });
        var hLat = (own && operatorLat !== null) ? operatorLat : homeLat, hLon = (own && operatorLat !== null) ? operatorLon : homeLon;
        var mine = [];
        function dot(lat, lon, color, size) {
            return L.marker([lat, lon], { interactive: false, keyboard: false, icon: L.divIcon({ className: '', iconAnchor: [size / 2, size / 2],
                html: '<div style=""width:' + size + 'px;height:' + size + 'px;background:' + color + ';border:2px solid #fff;border-radius:50%;box-shadow:0 0 3px rgba(0,0,0,0.6)""></div>' }) });
        }
        function km4X(lat1, lon1, lat2, lon2) {
            var r = Math.PI / 180, dLat = (lat2 - lat1) * r, dLon = (lon2 - lon1) * r;
            var a = Math.sin(dLat / 2) * Math.sin(dLat / 2) + Math.cos(lat1 * r) * Math.cos(lat2 * r) * Math.sin(dLon / 2) * Math.sin(dLon / 2);
            return 6371 * 2 * Math.atan2(Math.sqrt(a), Math.sqrt(1 - a));
        }
        // The compass points from home to the station; 'AZ --' while there is none.
        function compass4X(hasDx, az) {
            var t = document.getElementById('compass-text'), n = document.getElementById('compass-needle');
            if (t) t.innerHTML = hasDx ? 'AZ ' + Math.round(az) + '&deg;' : 'AZ --';
            if (n) n.setAttribute('transform', 'rotate(' + (hasDx ? az : 0) + ' 50 50)');
        }
        // The DX station is a purple dot (his choice) at the end of the line, bigger than the home dot so
        // it is noticed at once.
        function show4X(hasDx, lat, lon) {
            for (var i = 0; i < mine.length; i++) map.removeLayer(mine[i]);
            mine = [];
            if (hasDx) {
                mine.push(L.polyline(gcArcPoints(hLat, hLon, lat, lon, 100), { color: '#1565C0', weight: 2, dashArray: '6,5', opacity: 0.8, interactive: false }).addTo(map));
                mine.push(dot(lat, lon, '#8E44AD', 16).addTo(map));
            }
            if (own) mine.push(dot(hLat, hLon, '#1565C0', 10).addTo(map));   // the spots page has its own
            var box = document.getElementById('distance-box');
            if (box) {
                var km = hasDx ? km4X(hLat, hLon, lat, lon) : 0;
                box.innerHTML = !hasDx ? 'DIST --' : (useMiles ? 'DIST ' + Math.round(km / 1.609344) + ' mi' : 'DIST ' + Math.round(km) + ' km');
            }
        }
        window.updateDx = function(hasDx, lat, lon, az) {
            show4X(hasDx === '1', parseFloat(lat), parseFloat(lon));
            compass4X(hasDx === '1', parseFloat(az));
        };
        var dxNow = own && operatorLat !== null;
        show4X(dxNow, dxNow ? dxLat : 0, dxNow ? dxLon : 0);
        compass4X(dxNow, dxNow ? azimuthDeg : 0);
    }
    var israel = L.latLngBounds([29.45, 34.2], [33.4, 35.95]);
    function fitIsrael() {
        map.invalidateSize(false); map.fitBounds(israel, { padding: [2, 2], animate: false });
        if (window.placeGrid4X) window.placeGrid4X();
        if (window.declutter4X) window.declutter4X();
    }
    if (typeof radiusCircle !== 'undefined') { radiusCircle.setStyle({ opacity: 0 }); updateCircleVisibility = function() {}; }
    fitAll = fitIsrael;
    recenter = fitIsrael;
    fitIsrael();
    window.addEventListener('resize', fitIsrael);
})();
</script>
</body>";
            int at = html.LastIndexOf("</body>", StringComparison.Ordinal);
            return at < 0 ? html : html.Substring(0, at) + fourX + html.Substring(at + "</body>".Length);
        }

        // The corner button rolls through the three maps: Flat -> Polar -> 4X -> Flat.
        internal void ToggleProjection() => SetProjection(_is4X ? 0 : _isPolar ? 2 : 1);

        // Which map is showing: 0 Flat, 1 Polar, 2 4X.
        public int Projection => _is4X ? 2 : _isPolar ? 1 : 0;

        public void SetProjection(int projection)
        {
            bool polar = projection == 1, fourX = projection == 2;
            if (polar == _isPolar && fourX == _is4X) return;
            _isPolar = polar;
            _is4X = fourX;
            _clusterMapLoaded = false;
            _homeMapLoaded = false;
            _polarSpotsPageUp = _dxOnSpotsPage = false;
            _lastRenderedHtml = null;
            Properties.Settings.Default.MapUsePolar = _isPolar;
            Properties.Settings.Default.MapUse4X = _is4X;
            Properties.Settings.Default.Save();
            if (_isClusterMode)
                RenderClusterMap();
            else
                RenderMap();
        }

        public MapUserControl()
        {
            InitializeComponent();
            _is4X = Properties.Settings.Default.MapUse4X;
            _isPolar = !_is4X && Properties.Settings.Default.MapUsePolar;
            _tempMapFile = Path.Combine(Path.GetTempPath(), "holylogger_map.html");

            // The map's library and pages are read now, in the background, so the first draw does
            // not have to stop for them - see MapAssetProvider.WarmUp.
            bool warmPolar = _isPolar, warm4X = _is4X;
            System.Threading.ThreadPool.QueueUserWorkItem(_ => MapAssetProvider.WarmUp(warmPolar, warm4X));
            MapBrowser.ObjectForScripting = new MapScriptHelper(this);
            // The IE WebBrowser control resets its "Silent" flag on every navigation, so a script
            // error that fires while the page is still loading would pop the native IE error dialog
            // before LoadCompleted runs. Re-suppress on Navigated (fires before body scripts run) so
            // the dialog never appears on any navigation, not just the first.
            MapBrowser.Navigated += (s, e) => SuppressScriptErrors();
            MapBrowser.Navigating += (s, e) => IsPageLoading = true;
            MapBrowser.LoadCompleted += (s, e) =>
            {
                SuppressScriptErrors();
                InjectPinButton();
                ApplyBackground();
                ShowRotorLine();
                if (_isClusterMode)
                {
                    _clusterMapLoaded = true;
                    _spotsShown = null;     // a page just loaded
                }
                else if (_isPolar || _is4X)
                    _homeMapLoaded = true;
                if (_is4X)
                {
                    _4xLoaded = true;
                    // A station moved in place is not in a page loaded since (e.g. the spots page
                    // reloaded for a new radius): put it back.
                    if (_isClusterMode && _currentHomeLat.HasValue) TryUpdateDxViaJs();
                }
                AskPageToSayWhenPainted();
            };
            this.SizeChanged += MapUserControl_SizeChanged;
        }

        // A PAGE IS ON ITS WAY. True from the moment a map page is asked for until it is painted.
        // Until then the browser shows the page before it - or, the first time, plain white. The map
        // window uses this to stay unseen until there is a map to see (MapWindow.ShowWhenMapDrawn).
        public bool IsPageLoading { get; private set; }
        public event Action PagePainted;

        // LOADED IS NOT YET PAINTED. The browser says "load completed" and paints the page a moment
        // later, when it gets round to it - measured 0.06 to 0.2 s, and making it paint at once
        // (RedrawWindow) did not always help. So the page itself is asked: it calls back after
        // its second animation frame, and the first frame is the one that paints it.
        // A page that never answers is taken as painted after 0.3 s. The ticket tells this page's
        // answer from the answer of a page that was replaced before it could give one.
        private int _paintTicket;
        private System.Windows.Threading.DispatcherTimer _paintWait;

        private void AskPageToSayWhenPainted()
        {
            string ticket = (++_paintTicket).ToString(System.Globalization.CultureInfo.InvariantCulture);
            _paintWait?.Stop();
            _paintWait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _paintWait.Tick += (s, e) => RaisePagePainted(ticket);
            _paintWait.Start();
            try
            {
                MapBrowser.InvokeScript("eval", new object[] { @"
(function() {
    var frame = window.requestAnimationFrame || function(f) { setTimeout(f, 16); };
    frame(function() { frame(function() { try { window.external.PagePainted('" + ticket + @"'); } catch (e) {} }); });
})();" });
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        internal void RaisePagePainted(string ticket)
        {
            if (ticket != _paintTicket.ToString(System.Globalization.CultureInfo.InvariantCulture) || !IsPageLoading) return;
            _paintWait?.Stop();
            IsPageLoading = false;
            try { PagePainted?.Invoke(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // One reusable debounce timer for resize: dragging a window edge fires SizeChanged dozens of
        // times per second, and allocating a fresh DispatcherTimer per event was pure churn. Restarting
        // this one also debounces — only the LAST resize in a burst triggers the browser redraw.
        private System.Windows.Threading.DispatcherTimer _resizeRedrawTimer;

        private void MapUserControl_SizeChanged(object sender, System.Windows.SizeChangedEventArgs e)
        {
            // Trigger map redraw after resize with a small delay to ensure browser layout is updated
            if (_resizeRedrawTimer == null)
            {
                _resizeRedrawTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(100)
                };
                _resizeRedrawTimer.Tick += ResizeRedrawTimer_Tick;
            }
            _resizeRedrawTimer.Stop();    // restart on every resize -> fires once, after the burst
            _resizeRedrawTimer.Start();
        }

        // REDRAWN FOR ITS NEW SIZE, NOW. The map window hides itself while it is pinned or unpinned,
        // calls this, and shows itself again - so the map comes back already fitted, rather than
        // being seen at its old scale in the new frame and then jumping. The day/night shading is
        // NOT waited for: on the flat map it takes about 0.2 s, and a map that stays invisible that
        // much longer feels like a program that did not hear the click. It follows a moment later.
        public void RedrawForNewSize()
        {
            if (_resizeRedrawTimer != null) _resizeRedrawTimer.Stop();
            try
            {
                MapBrowser.InvokeScript("eval", new object[] { ResizeScript });
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void ResizeRedrawTimer_Tick(object sender, EventArgs args)
        {
            {
                _resizeRedrawTimer.Stop();
                try
                {
                    // Force the browser to recalculate and trigger resize by dispatching event
                    // and then explicitly forcing a layout recalculation
                    MapBrowser.InvokeScript("eval", new object[] { ResizeScript });
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        private const string ResizeScript = @"
                        (function() {
                            // The legacy WebBrowser engine may not support the Event() constructor,
                            // which throws 'object doesn't support this property or method'. Build the
                            // resize event in a way that works on both modern and legacy engines.
                            function fireResize() {
                                try {
                                    if (typeof Event === 'function') {
                                        window.dispatchEvent(new Event('resize'));
                                    } else if (document.createEvent) {
                                        var ev = document.createEvent('Event');
                                        ev.initEvent('resize', true, true);
                                        window.dispatchEvent(ev);
                                    } else if (window.fireEvent) {
                                        window.fireEvent('onresize');
                                    }
                                } catch (e) {}
                            }
                            fireResize();
                            if (typeof svg !== 'undefined') {
                                setTimeout(fireResize, 50);
                            }
                        })();
                        ";

        // Releases the underlying IE WebBrowser ActiveX control (a known memory/resource hog that is
        // not collected by GC alone). Call once at application shutdown.
        public void DisposeBrowser()
        {
            try
            {
                if (_resizeRedrawTimer != null) _resizeRedrawTimer.Stop();
                MapBrowser.Dispose();
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Updates only spot markers on the already-loaded map via JS — no page reload
        private void UpdateClusterSpotsJs(System.Collections.Generic.List<ClusterSpotInfo> spots)
        {
            if (!_clusterMapLoaded)
                return;
            try
            {
                // The page takes every spot off and draws them all again: not for the same spots it already shows.
                string json = SpotsJson(spots);
                if (json == _spotsShown) return;
                _spotsShown = null;
                MapBrowser.InvokeScript("updateClusterSpots", new object[] { json });
                _spotsShown = json;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private string SpotsJson(System.Collections.Generic.List<ClusterSpotInfo> spots)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder("[");
            bool isPolar = _isPolar;
            for (int i = 0; i < spots.Count; i++)
            {
                if (i > 0) sb.Append(",");
                var s = spots[i];
                string callsign = (s.Callsign ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
                string freq = (s.Freq ?? string.Empty).Replace("\"", "\\\"");
                string mode = (s.Mode ?? string.Empty).Replace("\"", "\\\"");
                string color = (s.Color ?? "#FF6600").Replace("\"", "\\\"");
                string band = (s.Band ?? string.Empty).Replace("\"", "\\\"");
                string spStr = (s.SpotterLat.HasValue && s.SpotterLon.HasValue)
                    ? (isPolar
                        ? "[" + s.SpotterLon.Value.ToString(ic) + "," + s.SpotterLat.Value.ToString(ic) + "]"
                        : "[" + s.SpotterLat.Value.ToString(ic) + "," + s.SpotterLon.Value.ToString(ic) + "]")
                    : "null";
                if (isPolar)
                    sb.AppendFormat(ic, "{{\"c\":[{0},{1}],\"sp\":{2},\"cs\":\"{3}\",\"f\":\"{4}\",\"m\":\"{5}\",\"k\":\"{6}\",\"b\":\"{7}\",\"of\":{8}}}",
                        s.Lon, s.Lat, spStr, callsign, freq, mode, color, band, s.IsOnFrequency ? 1 : 0);
                else
                    sb.AppendFormat(ic, "{{\"c\":[{0},{1}],\"sp\":{2},\"cs\":\"{3}\",\"f\":\"{4}\",\"m\":\"{5}\",\"k\":\"{6}\",\"b\":\"{7}\",\"of\":{8}}}",
                        s.Lat, s.Lon, spStr, callsign, freq, mode, color, band, s.IsOnFrequency ? 1 : 0);
            }
            sb.Append("]");
            return sb.ToString();
        }

        // THE ROUND MAP IS NOT RELOADED FOR A DX STATION AND BACK (2026-12-12). It has two pages, spots
        // and DX; typing a callsign loaded one and saving the QSO loaded the other again, with every
        // country and every spot - measured 1.2 s with 100 spots, in which the window could not answer.
        // Now the spots page stays and draws the DX station itself (showDxHere / showSpotsAgain in
        // ClusterPolarMapPage.html), as the 4X map already did. False = do it the old way: another page
        // is up, it is still loading, the home is a different one, or the page did not answer 'ok'.
        private bool SpotsPageReadyFor(double homeLat, double homeLon)
        {
            return _isPolar && _polarSpotsPageUp && _clusterMapLoaded
                && Math.Abs(_clusterHomeLat - homeLat) < 0.0001 && Math.Abs(_clusterHomeLon - homeLon) < 0.0001;
        }

        private bool TryShowDxOnSpotsPage()
        {
            if (!_currentHomeLat.HasValue || !_currentHomeLon.HasValue
                || !SpotsPageReadyFor(_currentHomeLat.Value, _currentHomeLon.Value)) return false;
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            bool hasSpotter = _currentSpotterLat.HasValue && _currentSpotterLon.HasValue;
            double az = (_currentAzimuth ?? 0) % 360;
            if (az < 0) az += 360;
            if (!AskSpotsPage("showDxHere", _currentLat.ToString(ic), _currentLon.ToString(ic), az.ToString(ic),
                              hasSpotter ? "1" : "0",
                              hasSpotter ? _currentSpotterLat.Value.ToString(ic) : "0",
                              hasSpotter ? _currentSpotterLon.Value.ToString(ic) : "0",
                              _currentRadiusKm.ToString(ic))) return false;
            _dxOnSpotsPage = true;
            return true;
        }

        private bool AskSpotsPage(string function, params object[] values)
        {
            _spotsShown = null;
            try { return (MapBrowser.InvokeScript(function, values) as string) == "ok"; }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        // Enlarges the map dot(s) for the given DX callsign — called while the user hovers a row in
        // the cluster list — so they can see where in the world that station is. No-op unless a
        // cluster map is currently loaded.
        public void HighlightSpot(string callsign)
        {
            if (!_isClusterMode || !_clusterMapLoaded || string.IsNullOrEmpty(callsign)) return;
            try { MapBrowser.InvokeScript("highlightSpot", new object[] { callsign, "" }); }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE SETUP WIZARD'S FRAME, drawn inside the page (his report, 2026-12-10: the map's own buttons
        // were not framed the way the wizard frames everything else). The wizard's light cannot reach into
        // the page, so the page draws the same amber frame round the elements named (ids, comma-separated);
        // an empty list takes the frames away. An id the loaded page does not have is passed over.
        public void WizardMark(string ids)
        {
            try
            {
                string list = (ids ?? string.Empty).Replace("'", "");
                MapBrowser.InvokeScript("eval", new object[] { @"
(function(ids){
  var old = document.querySelectorAll('.wiz-mark');
  for (var i = 0; i < old.length; i++) { old[i].style.outline = ''; old[i].style.outlineOffset = ''; old[i].className = old[i].className.replace(/\s*wiz-mark/g, ''); }
  if (!ids) return;
  var a = ids.split(',');
  for (var j = 0; j < a.length; j++) {
    var e = document.getElementById(a[j]);
    if (!e || e.offsetWidth === 0) continue;
    e.style.outline = '3px solid #FFB300';
    e.style.outlineOffset = '2px';
    e.className += ' wiz-mark';
  }
})('" + list + "');" });
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Restores all spot dots to their normal size (called when the hover leaves the row/grid).
        public void ClearSpotHighlight()
        {
            if (!_isClusterMode || !_clusterMapLoaded) return;
            try { MapBrowser.InvokeScript("clearSpotHighlight", new object[] { }); }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Marks the given callsigns' dots as on-frequency (light-green ring), restyling IN PLACE
        // like the hover highlight — so tuning the radio never forces a full spot re-render.
        public void SetOnFreqSpots(string callsignsCsv)
        {
            if (!_isClusterMode || !_clusterMapLoaded) return;
            _spotsShown = null;
            try { MapBrowser.InvokeScript("setOnFreqSpots", new object[] { callsignsCsv ?? string.Empty }); }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        public void ShowClusterSpots(System.Collections.Generic.IList<ClusterSpotInfo> spots, double homeLat, double homeLon, int radiusKm)
        {
            // Switching to cluster mode navigates independently of RenderMap; invalidate its dedupe
            // cache so a later identical home/DX render is never skipped over a cluster view.
            _lastRenderedHtml = null;
            var newSpots = new System.Collections.Generic.List<ClusterSpotInfo>(spots);

            // The round spots page is still up, showing a DX station: back to the spots, no reload.
            if (_dxOnSpotsPage && SpotsPageReadyFor(homeLat, homeLon)
                && AskSpotsPage("showSpotsAgain", SpotsJson(newSpots), radiusKm.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            {
                _dxOnSpotsPage = false;
                _isClusterMode = true;
                _clusterSpots = newSpots;
                _currentRadiusKm = radiusKm;
                PlaceholderPanel.Visibility = System.Windows.Visibility.Collapsed;
                MapBrowser.Visibility = System.Windows.Visibility.Visible;
                return;
            }

            bool homeChanged = !_isClusterMode
                || Math.Abs(_clusterHomeLat - homeLat) > 0.0001
                || Math.Abs(_clusterHomeLon - homeLon) > 0.0001;
            bool radiusChanged = _currentRadiusKm != radiusKm;

            _isClusterMode = true;
            _clusterSpots = newSpots;
            _clusterHomeLat = homeLat;
            _clusterHomeLon = homeLon;
            _currentRadiusKm = radiusKm;
            PlaceholderPanel.Visibility = System.Windows.Visibility.Collapsed;
            MapBrowser.Visibility = System.Windows.Visibility.Visible;

            if (_clusterMapLoaded && !homeChanged && !radiusChanged)
            {
                // Map is already loaded — just swap spot markers via JS, no reload
                UpdateClusterSpotsJs(newSpots);
            }
            else
            {
                _clusterMapLoaded = false;
                RenderClusterMap();
            }
        }

        private void RenderClusterMap()
        {
            var spots = _clusterSpots ?? new System.Collections.Generic.List<ClusterSpotInfo>();
            double homeLat = _clusterHomeLat;
            double homeLon = _clusterHomeLon;
            int radiusKm = _currentRadiusKm;

            if (_isPolar)
            {
                RenderClusterPolarMap(spots, homeLat, homeLon, radiusKm);
                return;
            }

            double marginMultiplier = 1.15;
            try
            {
                marginMultiplier = Properties.Settings.Default.MapAutoFitMargin;
                if (marginMultiplier < 1.0 || marginMultiplier > 2.0) marginMultiplier = 1.15;
            }
            catch { marginMultiplier = 1.15; }

            var ic = System.Globalization.CultureInfo.InvariantCulture;
            string homeLatJs = homeLat.ToString(ic);
            string homeLonJs = homeLon.ToString(ic);
            string marginJs = marginMultiplier.ToString(ic);
            if (radiusKm > FlatMapMaxRadiusKm) radiusKm = FlatMapMaxRadiusKm;   // see FlatMapRadii
            int radiusMeters = radiusKm * 1000;
            bool useMiles = string.Equals(Properties.Settings.Default.MapDistanceUnit, "Miles", System.StringComparison.OrdinalIgnoreCase);
            string useMilesJs = useMiles ? "true" : "false";

            int[] radiiOptions = FlatMapRadii;
            var options = new System.Text.StringBuilder();
            foreach (int r in radiiOptions)
            {
                string label = useMiles
                    ? Math.Round(r * 0.621371).ToString(ic) + " mi"
                    : r.ToString(ic) + " km";
                options.AppendFormat("<option value='{0}'{1}>{2}</option>", r, r == radiusKm ? " selected" : "", label);
            }

            var spotsJs = new System.Text.StringBuilder("[");
            for (int i = 0; i < spots.Count; i++)
            {
                if (i > 0) spotsJs.Append(",");
                var s = spots[i];
                string callsign = (s.Callsign ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
                string freq = (s.Freq ?? string.Empty).Replace("\"", "\\\"");
                string mode = (s.Mode ?? string.Empty).Replace("\"", "\\\"");
                string color = (s.Color ?? "#FF6600").Replace("\"", "\\\"");
                string band = (s.Band ?? string.Empty).Replace("\"", "\\\"");
                string spStr = (s.SpotterLat.HasValue && s.SpotterLon.HasValue)
                    ? "[" + s.SpotterLat.Value.ToString(ic) + "," + s.SpotterLon.Value.ToString(ic) + "]"
                    : "null";
                spotsJs.AppendFormat(ic, "{{\"c\":[{0},{1}],\"sp\":{2},\"cs\":\"{3}\",\"f\":\"{4}\",\"m\":\"{5}\",\"k\":\"{6}\",\"b\":\"{7}\",\"of\":{8}}}",
                    s.Lat, s.Lon, spStr, callsign, freq, mode, color, band, s.IsOnFrequency ? 1 : 0);
            }
            spotsJs.Append("]");

            string html = MapPage.ClusterFlat.Fill(
                "leafletStyle", MapAssetProvider.LeafletStyleTag,
                "radiusOptions", options.ToString(),
                "countryData", MapAssetProvider.CountryDataScriptTag,
                "leafletScript", MapAssetProvider.LeafletScriptTag + MapAssetProvider.LeafletDefaultIconScriptTag,
                "homeLat", homeLatJs,
                "homeLon", homeLonJs,
                "radiusMeters", radiusMeters.ToString(ic),
                "useMiles", useMilesJs,
                "showDayNight", (Properties.Settings.Default.MapShowDayNight ? "true" : "false"),
                "blackWhite", (Properties.Settings.Default.MapBlackWhite ? "true" : "false"),
                "spots", spotsJs.ToString());
            if (_is4X) { html = Make4X(html); Mark4XNavigating(homeLat, homeLon); }

            File.WriteAllText(_tempMapFile, html, System.Text.Encoding.UTF8);
            var uriBuilder = new UriBuilder(new Uri(_tempMapFile));
            uriBuilder.Query = "v=" + DateTime.UtcNow.Ticks.ToString();
            MapBrowser.Navigate(uriBuilder.Uri);
        }

        private void RenderClusterPolarMap(System.Collections.Generic.List<ClusterSpotInfo> spots, double homeLat, double homeLon, int radiusKm)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            double marginMultiplier = 1.15;
            try
            {
                marginMultiplier = Properties.Settings.Default.MapAutoFitMargin;
                if (marginMultiplier < 1.0 || marginMultiplier > 2.0) marginMultiplier = 1.15;
            }
            catch { marginMultiplier = 1.15; }

            bool useMiles = string.Equals(Properties.Settings.Default.MapDistanceUnit, "Miles", System.StringComparison.OrdinalIgnoreCase);
            int[] radiiOptions = { 100, 250, 500, 1000, 2000, 3500, 5000, 7500, 10000, 15000, 20000 };
            var options = new System.Text.StringBuilder();
            foreach (int r in radiiOptions)
            {
                string label = useMiles
                    ? Math.Round(r * 0.621371).ToString(ic) + " mi"
                    : r.ToString(ic) + " km";
                options.AppendFormat("<option value='{0}'{1}>{2}</option>", r, r == radiusKm ? " selected" : "", label);
            }

            var spotsJs = new System.Text.StringBuilder("[");
            for (int i = 0; i < spots.Count; i++)
            {
                if (i > 0) spotsJs.Append(",");
                var s = spots[i];
                string callsign = (s.Callsign ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
                string freq = (s.Freq ?? string.Empty).Replace("\"", "\\\"");
                string mode = (s.Mode ?? string.Empty).Replace("\"", "\\\"");
                string color = (s.Color ?? "#FF6600").Replace("\"", "\\\"");
                string band = (s.Band ?? string.Empty).Replace("\"", "\\\"");
                // polar projection expects [lon, lat]
                string spStr = (s.SpotterLat.HasValue && s.SpotterLon.HasValue)
                    ? "[" + s.SpotterLon.Value.ToString(ic) + "," + s.SpotterLat.Value.ToString(ic) + "]"
                    : "null";
                spotsJs.AppendFormat(ic, "{{\"c\":[{0},{1}],\"sp\":{2},\"cs\":\"{3}\",\"f\":\"{4}\",\"m\":\"{5}\",\"k\":\"{6}\",\"b\":\"{7}\",\"of\":{8}}}",
                    s.Lon, s.Lat, spStr, callsign, freq, mode, color, band, s.IsOnFrequency ? 1 : 0);
            }
            spotsJs.Append("]");

            string homeLatJs = homeLat.ToString(ic);
            string homeLonJs = homeLon.ToString(ic);
            string marginJs = marginMultiplier.ToString(ic);
            string useMilesJs = useMiles ? "true" : "false";

            string html = MapPage.ClusterPolar.Fill(
                "background", BackgroundHex,
                "radiusOptions", options.ToString(),
                "d3Script", MapAssetProvider.D3ScriptTag,
                "countryData", MapAssetProvider.CountryDataScriptTag,
                "homeLat", homeLatJs,
                "homeLon", homeLonJs,
                "radiusKm", radiusKm.ToString(),
                "margin", marginJs,
                "useMiles", useMilesJs,
                "showDayNight", (Properties.Settings.Default.MapShowDayNight ? "true" : "false"),
                "blackWhite", (Properties.Settings.Default.MapBlackWhite ? "true" : "false"),
                "spots", spotsJs.ToString(),
                "autoZoom", (Properties.Settings.Default.MapAutoZoom ? "true" : "false"));

            _clusterMapLoaded = false;   // until LoadCompleted
            _homeMapLoaded = false;      // the round DX page is gone
            _polarSpotsPageUp = true;
            _dxOnSpotsPage = false;

            File.WriteAllText(_tempMapFile, html, System.Text.Encoding.UTF8);
            var uriBuilder = new UriBuilder(new Uri(_tempMapFile));
            uriBuilder.Query = "v=" + DateTime.UtcNow.Ticks.ToString();
            MapBrowser.Navigate(uriBuilder.Uri);
        }

        // THE 4X MAP IS NEVER RELOADED FOR A NEW STATION. Whichever 4X page is showing (spots or
        // home/DX) draws the line, dot, compass and distance itself (updateDx, see Make4X), so a
        // station typed, changed or cleared is moved in place when the page has the same home.
        // Measured: a reload held the window about 1 s; the in-place move takes 2-3 ms. The spots
        // page stays the spots page - and its radius is left alone, or the next spot update would
        // see a "changed" radius and reload it after all.
        private bool _4xLoaded;
        private double _4xHomeLat = double.NaN, _4xHomeLon = double.NaN;

        private void Mark4XNavigating(double homeLat, double homeLon)
        {
            _4xLoaded = false;
            _4xHomeLat = homeLat;
            _4xHomeLon = homeLon;
        }

        public void ShowMap(double lat, double lon, int radiusKm, double? azimuthDeg = null, double? homeLat = null, double? homeLon = null, double? spotterLat = null, double? spotterLon = null)
        {
            ShowMapCore(lat, lon, radiusKm, azimuthDeg, homeLat, homeLon, spotterLat, spotterLon, draw: true);
        }

        // THE HOME MAP AND THE SPOTS ON IT, IN ONE DRAWING.
        //
        // The main window used to ask for these one after the other: ShowMap, then ShowClusterSpots.
        // ShowMap loaded the home page into the browser, and ShowClusterSpots at once loaded the
        // spots page over it - the first page was never seen, and loading a page holds the window's
        // thread. Measured at program start: two page loads, about one second, where one is enough.
        // Here everything ShowMap remembers is remembered as before, only its page is not drawn;
        // the spots page that follows shows the same home with the spots on it.
        // (On the 4X map with the same home already showing, ShowMap draws no page anyway - it only
        // takes the DX station off in place - and that still happens.)
        public void ShowHomeWithSpots(double lat, double lon, int radiusKm, System.Collections.Generic.IList<ClusterSpotInfo> spots)
        {
            ShowMapCore(lat, lon, radiusKm, null, null, null, null, null, draw: false);
            ShowClusterSpots(spots, lat, lon, radiusKm);
        }

        private void ShowMapCore(double lat, double lon, int radiusKm, double? azimuthDeg, double? homeLat, double? homeLon, double? spotterLat, double? spotterLon, bool draw)
        {
            double centerLat = homeLat ?? lat, centerLon = homeLon ?? lon;
            if (_is4X && _4xLoaded && MapBrowser.Visibility == System.Windows.Visibility.Visible
                && Math.Abs(_4xHomeLat - centerLat) < 1e-9 && Math.Abs(_4xHomeLon - centerLon) < 1e-9)
            {
                _currentLat = lat;
                _currentLon = lon;
                _currentAzimuth = azimuthDeg;
                _currentHomeLat = homeLat;
                _currentHomeLon = homeLon;
                _currentSpotterLat = spotterLat;
                _currentSpotterLon = spotterLon;
                if (TryUpdateDxViaJs())
                {
                    _lastRenderedHtml = null;
                    return;
                }
            }

            _isClusterMode = false;
            _currentLat = lat;
            _currentLon = lon;
            _currentRadiusKm = radiusKm;
            _currentAzimuth = azimuthDeg;
            _currentHomeLat = homeLat;
            _currentHomeLon = homeLon;
            _currentSpotterLat = spotterLat;
            _currentSpotterLon = spotterLon;
            PlaceholderPanel.Visibility = System.Windows.Visibility.Collapsed;
            MapBrowser.Visibility = System.Windows.Visibility.Visible;
            if (draw) RenderMap();
        }

          public void RefreshMap()
          {
            if (MapBrowser.Visibility == System.Windows.Visibility.Visible)
            {
              if (_isClusterMode)
                RenderClusterMap();
              else
              {
                // A setting written into the page itself changed (units, colours): the spots page that
                // is drawing the DX station is an old one, so a new page is loaded.
                _polarSpotsPageUp = _dxOnSpotsPage = false;
                RenderMap();
              }
            }
          }

        // Tracks the last HTML navigated to via RenderMap so we can skip redundant reloads (e.g. the
        // two SetAzimuth calls per lookup that resolve to the same spot). Navigation itself stays
        // synchronous so the render order is preserved (e.g. ClearAzimuth renders home then cluster).
        private string _lastRenderedHtml;

        private void RenderMap()
        {
            if (TryShowDxOnSpotsPage())
            {
                _lastRenderedHtml = null;
                return;
            }

            double marginMultiplier = 1.15; // default
            try
            {
                marginMultiplier = Properties.Settings.Default.MapAutoFitMargin;
                if (marginMultiplier < 1.0 || marginMultiplier > 2.0)
                    marginMultiplier = 1.15;
            }
            catch
            {
                marginMultiplier = 1.15;
            }

            // FAST PATH: polar home/DX map already loaded and the home (map center) is unchanged.
            // Only the DX/spotter/zoom differ, so push them via JS (no reload, no d3 re-parse, no
            // country rebuild). This is what makes clearing the DX callsign (F9) react quickly.
            double centerLatNow = _currentHomeLat ?? _currentLat;
            double centerLonNow = _currentHomeLon ?? _currentLon;
            // The 4X home page has the same updateDx (see Make4X), so a new grid moves the line in place.
            if ((_isPolar || _is4X) && !_isClusterMode && _homeMapLoaded
                && _renderedHomeLat.HasValue && _renderedHomeLon.HasValue
                && Math.Abs(_renderedHomeLat.Value - centerLatNow) < 1e-9
                && Math.Abs(_renderedHomeLon.Value - centerLonNow) < 1e-9)
            {
                if (TryUpdateDxViaJs())
                {
                    _lastRenderedHtml = null;  // overlay changed; force a real diff on the next full render
                    return;
                }
            }

            string html = _isPolar
                ? BuildPolarMapHtml(_currentLat, _currentLon, _currentRadiusKm, _currentAzimuth, _currentHomeLat, _currentHomeLon, marginMultiplier, _currentSpotterLat, _currentSpotterLon)
                : BuildFlatMapHtml(_currentLat, _currentLon, _currentRadiusKm, _currentAzimuth, _currentHomeLat, _currentHomeLon, marginMultiplier, _currentSpotterLat, _currentSpotterLon);
            if (_is4X) html = Make4X(html);

            // Identical map: nothing changed, skip the costly IE reload.
            if (html == _lastRenderedHtml) return;
            _lastRenderedHtml = html;
            if (_is4X) Mark4XNavigating(centerLatNow, centerLonNow);

            // A full reload is happening: remember the home/center it loads with, and mark the map
            // not-yet-loaded until LoadCompleted (so DX changes during the load still reload safely).
            _homeMapLoaded = false;
            _polarSpotsPageUp = _dxOnSpotsPage = false;   // this page replaces it
            _renderedHomeLat = centerLatNow;
            _renderedHomeLon = centerLonNow;

            File.WriteAllText(_tempMapFile, html, System.Text.Encoding.UTF8);
            var uriBuilder = new UriBuilder(new Uri(_tempMapFile));
            uriBuilder.Query = "v=" + DateTime.UtcNow.Ticks.ToString();
            MapBrowser.Navigate(uriBuilder.Uri);
        }

        // Push the current DX / spotter / radius to the already-loaded polar home map's updateDx()
        // JS function, so the map updates without a full reload. Returns false if the call fails
        // (then RenderMap falls back to a full reload).
        private bool TryUpdateDxViaJs()
        {
            try
            {
                var ic = System.Globalization.CultureInfo.InvariantCulture;
                bool hasDx = _currentHomeLat.HasValue && _currentHomeLon.HasValue;   // home set => lat/lon is a real DX
                bool hasSp = _currentSpotterLat.HasValue && _currentSpotterLon.HasValue;
                double az = _currentAzimuth ?? 0;
                MapBrowser.InvokeScript("updateDx", new object[]
                {
                    hasDx ? "1" : "0",
                    _currentLat.ToString(ic),
                    _currentLon.ToString(ic),
                    az.ToString(ic),
                    hasSp ? "1" : "0",
                    hasSp ? _currentSpotterLat.Value.ToString(ic) : "0",
                    hasSp ? _currentSpotterLon.Value.ToString(ic) : "0",
                    _currentRadiusKm.ToString(ic)
                });
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void ClearMap()
        {
            _lastRenderedHtml = null;
            MapBrowser.Visibility = System.Windows.Visibility.Collapsed;
            PlaceholderPanel.Visibility = System.Windows.Visibility.Visible;
        }

        public void ShowPlaceholder(string message)
        {
            _lastRenderedHtml = null;
            PlaceholderText.Text = System.Net.WebUtility.HtmlDecode(message);
            MapBrowser.Visibility = System.Windows.Visibility.Collapsed;
            PlaceholderPanel.Visibility = System.Windows.Visibility.Visible;
        }


        private string BuildFlatMapHtml(double lat, double lon, int radiusKm, double? azimuthDeg, double? homeLat = null, double? homeLon = null, double marginMultiplier = 1.15, double? spotterLat = null, double? spotterLon = null)
        {
            // Never the compass. "Compass" is a choice for the picture area of the main window, and the
            // map used to BE that area, so it read the same setting. The map has its own window now;
            // the compass is drawn by the main window, and this window always shows a map. The page
            // (MapAssets\FlatMapPage.html) therefore carries the map's own sizes and colours as plain
            // text, where it used to choose between them and the compass's on every draw.
            // Always show compass overlay if azimuth is provided
            bool hasAzimuth = azimuthDeg.HasValue;

            string latStr = lat.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string lonStr = lon.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string marginJs = marginMultiplier.ToString(System.Globalization.CultureInfo.InvariantCulture);
          bool useMiles = string.Equals(Properties.Settings.Default.MapDistanceUnit, "Miles", StringComparison.OrdinalIgnoreCase);
          string useMilesJs = useMiles ? "true" : "false";
            // No 20000 on the flat map: at 15000 it already shows the whole world, so 20000 changed
            // nothing (4Z1GY, 8.9.12). A radius saved from the polar map is brought down to match.
            if (radiusKm > FlatMapMaxRadiusKm) radiusKm = FlatMapMaxRadiusKm;
            int radiusMeters = radiusKm * 1000;
            int[] radiiOptions = FlatMapRadii;
          string azimuthJs = "0";
          if (azimuthDeg.HasValue)
          {
            double normalizedAzimuth = azimuthDeg.Value % 360;
            if (normalizedAzimuth < 0)
              normalizedAzimuth += 360;
            azimuthJs = normalizedAzimuth.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
          }            string homeLatJs = homeLat.HasValue ? homeLat.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null";
            string homeLonJs = homeLon.HasValue ? homeLon.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null";            var options = new System.Text.StringBuilder();
            foreach (int r in radiiOptions)
            {
              string optionText = useMiles
                ? Math.Round(r * 0.621371).ToString(System.Globalization.CultureInfo.InvariantCulture) + " mi"
                : r.ToString(System.Globalization.CultureInfo.InvariantCulture) + " km";
              options.AppendFormat("<option value='{0}'{1}>{2}</option>", r, r == radiusKm ? " selected" : "", optionText);
            }

            // Spotter of the selected cluster spot, so the DE button can center on it (matches the
            // polar home/DX map). No spotter -> DE falls back to centering on home.
            bool hasSpotter = spotterLat.HasValue && spotterLon.HasValue;
            string hasSpotterJs = hasSpotter ? "true" : "false";
            string spotterLatJs = hasSpotter ? spotterLat.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "0";
            string spotterLonJs = hasSpotter ? spotterLon.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "0";

            return MapPage.Flat.Fill(
                "azimuthBoxDisplay", (hasAzimuth ? "flex" : "none"),
                "leafletStyle", MapAssetProvider.LeafletStyleTag,
                "radiusOptions", options.ToString(),
                "leafletScript", MapAssetProvider.LeafletScriptTag + MapAssetProvider.LeafletDefaultIconScriptTag,
                "lat", latStr,
                "lon", lonStr,
                "azimuth", azimuthJs,
                "radiusMeters", radiusMeters.ToString(),
                "margin", marginJs,
                "useMiles", useMilesJs,
                "homeLat", homeLatJs,
                "homeLon", homeLonJs,
                "spotterLat", spotterLatJs,
                "spotterLon", spotterLonJs,
                "hasSpotter", hasSpotterJs);
        }

        private string BuildPolarMapHtml(double dxLat, double dxLon, int radiusKm, double? azimuthDeg, double? homeLat = null, double? homeLon = null, double marginMultiplier = 1.15, double? spotterLat = null, double? spotterLon = null)
        {
            // Center on home QTH; fall back to DX if no home available.
            double centerLat = homeLat.HasValue ? homeLat.Value : dxLat;
            double centerLon = homeLon.HasValue ? homeLon.Value : dxLon;
          // Spotter of the selected cluster spot (so the DE button can center on it).
          bool hasSpotter = spotterLat.HasValue && spotterLon.HasValue;
          string hasSpotterJs = hasSpotter ? "true" : "false";
          string spotterLatJs = hasSpotter ? spotterLat.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "0";
          string spotterLonJs = hasSpotter ? spotterLon.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "0";
          bool hasHomeReference = homeLat.HasValue && homeLon.HasValue;
          bool useMiles = string.Equals(Properties.Settings.Default.MapDistanceUnit, "Miles", StringComparison.OrdinalIgnoreCase);
          string useMilesJs = useMiles ? "true" : "false";
          string hasHomeReferenceJs = hasHomeReference ? "true" : "false";
            string centerLatJs = centerLat.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string centerLonJs = centerLon.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string dxLatJs = dxLat.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string dxLonJs = dxLon.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string marginJs = marginMultiplier.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string azJs = "0";
            if (azimuthDeg.HasValue)
            {
                double norm = azimuthDeg.Value % 360;
                if (norm < 0) norm += 360;
                azJs = norm.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            }
            int[] radiiOptions = { 100, 250, 500, 1000, 2000, 3500, 5000, 7500, 10000, 15000, 20000 };
            var options = new System.Text.StringBuilder();
            foreach (int r in radiiOptions)
            {
              string optionText = useMiles
                ? Math.Round(r * 0.621371).ToString(System.Globalization.CultureInfo.InvariantCulture) + " mi"
                : r.ToString(System.Globalization.CultureInfo.InvariantCulture) + " km";
              options.AppendFormat("<option value='{0}'{1}>{2}</option>", r, r == radiusKm ? " selected" : "", optionText);
            }

            return MapPage.Polar.Fill(
                "background", BackgroundHex,
                "radiusOptions", options.ToString(),
                "d3Script", MapAssetProvider.D3ScriptTag,
                "countryData", MapAssetProvider.CountryDataScriptTag,
                "centerLat", centerLatJs,
                "centerLon", centerLonJs,
                "dxLat", dxLatJs,
                "dxLon", dxLonJs,
                "azimuth", azJs,
                "radiusKm", radiusKm.ToString(),
                "margin", marginJs,
                "useMiles", useMilesJs,
                "hasHomeReference", hasHomeReferenceJs,
                "spotterLat", spotterLatJs,
                "spotterLon", spotterLonJs,
                "hasSpotter", hasSpotterJs,
                "blackWhite", (Properties.Settings.Default.MapBlackWhite ? "true" : "false"));
        }

        private void SuppressScriptErrors()
        {
            try
            {
                dynamic activeX = typeof(WebBrowser)
                    .GetProperty("ActiveXInstance", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.GetValue(MapBrowser, null);
                if (activeX != null)
                    activeX.Silent = true;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        public void ShowMapView()
        {
            try
            {
                MapBrowser.InvokeScript("showMapView");
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        public void ShowCompassView()
        {
            try
            {
                MapBrowser.InvokeScript("showCompassView");
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }
    }
}

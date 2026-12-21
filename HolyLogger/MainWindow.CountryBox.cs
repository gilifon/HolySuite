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
    // The country box and the flag.
    public partial class MainWindow
    {
        internal static readonly Dictionary<string, string> DxccNameToIso = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {"Afghanistan","af"},{"Agalega & St. Brandon","mu"},{"Aland Is.","fi"},{"Alaska","us"},
            {"Albania","al"},{"Algeria","dz"},{"Andaman & Nicobar Is.","in"},
            {"Andorra","ad"},{"Angola","ao"},{"Antarctica","aq"},
            {"Antigua & Barbuda","ag"},{"Argentina","ar"},{"Armenia","am"},{"Aruba","aw"},
            {"Ascension I.","sh"},{"Australia","au"},{"Austria","at"},{"Aves I.","ve"},
            {"Azores","pt"},{"Azerbaijan","az"},{"Bahamas","bs"},{"Bahrain","bh"},
            {"Bangladesh","bd"},{"Barbados","bb"},{"Belarus","by"},{"Belgium","be"},
            {"Belize","bz"},{"Benin","bj"},{"Bhutan","bt"},
            {"Bolivia","bo"},{"Bosnia-Herzegovina","ba"},{"Botswana","bw"},
            {"Bouvet","no"},{"Brazil","br"},{"British Virgin Is.","vg"},{"Brunei Darussalam","bn"},
            {"Bulgaria","bg"},{"Burkina Faso","bf"},{"Burundi","bi"},{"Cambodia","kh"},
            {"Cameroon","cm"},{"Canada","ca"},{"Canary Is.","es"},{"Cape Verde","cv"},{"Cabo Verde","cv"},
            {"Cayman Is.","ky"},{"Central Africa","cf"},{"Ceuta & Melilla","es"},{"Chad","td"},
            {"Chagos Is.","gb"},{"Chatham Is.","nz"},{"Chesterfield Is.","nc"},{"Chile","cl"},
            {"China","cn"},{"Cocos I.","cr"},{"Colombia","co"},
            {"Comoros","km"},{"Congo","cg"},{"Conway Reef","fj"},{"Corsica","fr"},
            {"Costa Rica","cr"},{"Cote d'Ivoire","ci"},{"Crete","gr"},{"Croatia","hr"},
            {"Cuba","cu"},{"Cyprus","cy"},
            {"Czech Republic","cz"},{"Dem. Rep. Of Congo","cd"},{"Denmark","dk"},{"Desecheo I.","pr"},
            {"Djibouti","dj"},{"Dodecanese","gr"},{"Dominica","dm"},{"Dominican Republic","do"},
            {"East Malaysia","my"},{"East Timor","tl"},{"Easter I.","cl"},
            {"Ecuador","ec"},{"Egypt","eg"},{"El Salvador","sv"},{"England","gb"},
            {"Equatorial Guinea","gq"},{"Eritrea","er"},{"Estonia","ee"},{"Ethiopia","et"},
            {"European Russia","ru"},{"Falkland Is.","fk"},{"Faroe Is.","fo"},{"Fed. Rep. of Germany","de"},
            {"Fernando de Noronha","br"},{"Fiji","fj"},{"Finland","fi"},{"France","fr"},
            {"Franz Josef Land","ru"},{"French Polynesia","pf"},{"Gabon","ga"},
            {"Galapagos Is.","ec"},{"Georgia","ge"},{"Ghana","gh"},{"Gibraltar","gi"},
            {"Greece","gr"},{"Greenland","gl"},{"Grenada","gd"},
            {"Guam","gu"},{"Guantanamo Bay","cu"},{"Guatemala","gt"},
            {"Guinea","gn"},{"Guinea-Bissau","gw"},{"Guyana","gy"},
            {"Haiti","ht"},{"Hawaii","us"},{"Honduras","hn"},
            {"Hong Kong","hk"},{"Hungary","hu"},{"Iceland","is"},{"India","in"},
            {"Indonesia","id"},{"Iran","ir"},{"Iraq","iq"},{"Ireland","ie"},
            {"Isle of Man","im"},{"Israel","il"},{"Italy","it"},{"ITU HQ","ch"},
            {"Jamaica","jm"},{"Jan Mayen","no"},{"Japan","jp"},{"Jersey","je"},
            {"Jordan","jo"},{"Juan Fernandez Is.","cl"},{"Kaliningrad","ru"},
            {"Kazakhstan","kz"},{"Kenya","ke"},{"Kermadec Is.","nz"},
            {"Kuwait","kw"},{"Kyrgystan","kg"},{"Laos","la"},{"Latvia","lv"},
            {"Lebanon","lb"},{"Lesotho","ls"},{"Liberia","lr"},{"Libya","ly"},
            {"Liechtenstein","li"},{"Lithuania","lt"},{"Lord Howe I.","au"},{"Luxembourg","lu"},
            {"Macao","mo"},{"Macedonia","mk"},{"Macquarie I.","au"},{"Madagascar","mg"},
            {"Madeira Is.","pt"},{"Maldives","mv"},{"Malawi","mw"},{"Malaysia","my"},
            {"Mali","ml"},{"Malpelo I.","co"},{"Malta","mt"},{"Mariana Is.","mp"},
            {"Market Reef","fi"},{"Marshall Is.","mh"},{"Mauritania","mr"},
            {"Mauritius","mu"},{"Mellish Reef","au"},{"Mexico","mx"},
            {"Micronesia","fm"},{"Minami Torishima","jp"},{"Moldova","md"},
            {"Monaco","mc"},{"Mongolia","mn"},{"Montenegro","me"},{"Montserrat","ms"},
            {"Morocco","ma"},{"Mount Athos","gr"},{"Mozambique","mz"},{"Myanmar","mm"},
            {"Namibia","na"},{"Nauru","nr"},{"Nepal","np"},{"Netherlands","nl"},
            {"New Caledonia","nc"},{"New Zealand","nz"},{"New Zealand Subantarctic Islands","nz"},{"Nicaragua","ni"},
            {"Niger","ne"},{"Nigeria","ng"},{"Norfolk I.","nf"},
            {"North Korea","kp"},{"Northern Ireland","gb"},{"Norway","no"},{"Ogasawara","jp"},
            {"Oman","om"},{"Pakistan","pk"},{"Palestine","ps"},{"Palau","pw"},
            {"Panama","pa"},{"Papua New Guinea","pg"},{"Paraguay","py"},{"Peru","pe"},
            {"Peter I I.","no"},{"Philippines","ph"},{"Poland","pl"},
            {"Portugal","pt"},{"Pratas","tw"},{"Puerto Rico","pr"},{"Qatar","qa"},
            {"Republic of Kosovo","xk"},{"Reunion","re"},{"Rodriguez I.","mu"},{"Romania","ro"},
            {"Rotuma I.","fj"},{"Russia","ru"},{"Asiatic Russia","ru"},{"Rwanda","rw"},
            {"Sao Tome & Principe","st"},
            {"Sardinia","it"},{"Saudi Arabia","sa"},{"Scarborough Reef","ph"},{"Scotland","gb"},
            {"Senegal","sn"},{"Serbia","rs"},{"Seychelles","sc"},{"Sierra Leone","sl"},
            {"Singapore","sg"},{"Slovak Republic","sk"},{"Slovenia","si"},{"Solomon Is.","sb"},
            {"Somalia","so"},{"South Africa","za"},{"South Korea","kr"},
            {"South Sudan","ss"},
            {"Sov. Mil. Order of Malta","it"},{"Spain","es"},{"Spratly Is.","ph"},{"Sri Lanka","lk"},
            {"St. Helena","sh"},{"St. Kitts & Nevis","kn"},{"St. Lucia","lc"},{"St. Maarten","sx"},
            {"St. Peter & St. Paul Rocks","br"},{"St. Pierre & Miquelon","fr"},{"St. Vincent","vc"},
            {"Sudan","sd"},{"Suriname","sr"},{"Swaziland","sz"},
            {"Sweden","se"},{"Switzerland","ch"},{"Syria","sy"},{"Taiwan","tw"},
            {"Tajikistan","tj"},{"Tanzania","tz"},{"Temotu Province","sb"},{"Thailand","th"},
            {"The Gambia","gm"},{"Togo","tg"},{"Tonga","to"},
            {"Trinidad & Tobago","tt"},{"Trindade & Martim Vaz Is.","br"},{"Tunisia","tn"},
            {"Turkey","tr"},{"Turkmenistan","tm"},{"Turks & Caicos Is.","tc"},{"Tuvalu","tv"},
            {"Uganda","ug"},{"UK Sovereign Base Areas on Cyprus","cy"},{"Ukraine","ua"},{"United Arab Emirates","ae"},
            {"United States of America","us"},{"Uruguay","uy"},{"Uzbekistan","uz"},
            {"Vanuatu","vu"},{"Vatican","va"},{"Venezuela","ve"},{"Vietnam","vn"},
            {"Virgin Is.","vi"},{"Wales","gb"},{"Wallis & Futuna Is.","wf"},{"West Malaysia","my"},
            {"Western Samoa","ws"},{"Willis I.","au"},{"Yemen","ye"},
            {"Zambia","zm"},{"Zimbabwe","zw"},{"Balearic Is.","es"},{"C. Kiribati (British Phoenix Is.)","ki"},
            {"E. Kiribati (Line Is.)","ki"},{"W. Kiribati (Gilbert Is. )","ki"},{"Banaba I. (Ocean I.)","ki"},
            {"San Andres & Providencia","co"},{"San Felix & San Ambrosio","cl"},{"Navassa I.","ht"},
            {"American Samoa","us"},{"Austral I.","fr"},{"Baker & Howland Is.","us"},{"Christmas I.","au"},
            {"Clipperton I.","fr"},{"Johnston I.","us"},{"Kure I.","us"},{"Lakshadweep Is.","in"},
            {"Marquesas I.","fr"},{"N. Cook Is.","nz"},{"Pagalu I.","gq"},{"Palmyra & Jarvis Is.","us"},
            {"Prince Edward & Marion Is.","za"},{"Revilla Gigedo","mx"},{"S. Cook Is.","nz"},{"Sable I.","ca"},
            {"San Marino","sm"},{"St. Paul I.","ca"},{"Swains I.","us"},{"Tristan da Cunha & Gough I.","gb"},
            {"Wake I.","us"},
            {"Amsterdam & St. Paul Is.","fr"},{"Anguilla","gb"},{"Bermuda","gb"},
            {"Bonaire","nl"},{"Cocos (Keeling) Is.","au"},{"Crozet I.","fr"},{"Curacao","nl"},
            {"Ducie I.","gb"},{"French Guiana","fr"},{"Glorioso Is.","fr"},{"Guadeloupe","fr"},
            {"Guernsey","gb"},{"Heard I.","au"},{"Juan de Nova, Europa","fr"},{"Kerguelen Is.","fr"},
            {"Martinique","fr"},{"Mayotte","fr"},{"Midway I.","us"},
            {"Pitcairn I.","gb"},{"Saba & St. Eustatius","nl"},
            {"Saint Barthelemy","fr"},{"Saint Martin","fr"},{"South Georgia I.","gb"},
            {"South Orkney Is.","gb"},{"South Sandwich Is.","gb"},{"South Shetland Is.","gb"},
            {"St Maarten","nl"},{"Svalbard","no"},{"Tokelau Is.","nz"},{"Tromelin I.","fr"},
            {"Western Sahara","ma"},{"Niue","nu"},{"United Nations HQ","un"},
            // --- cty.dat (AD1C) entity name spellings ---
            // The resolver now returns cty.dat's names, which differ in spelling from the older
            // table above (e.g. "...Islands" vs "...Is.", "United States" vs "...of America").
            // These re-key the SAME flag images to the new names. The older spellings are kept
            // above so previously-logged QSOs (stored under the old names) keep their flags.
            {"African Italy","it"},{"Aland Islands","fi"},{"Annobon Island","gq"},
            {"Ascension Island","sh"},{"Asiatic Turkey","tr"},{"Austral Islands","fr"},
            {"Aves Island","ve"},{"Baker & Howland Islands","us"},{"Balearic Islands","es"},
            {"Banaba Island","ki"},{"Bear Island","no"},{"British Virgin Islands","vg"},
            {"Canary Islands","es"},{"Cayman Islands","ky"},{"Central African Republic","cf"},
            {"Central Kiribati","ki"},{"Chagos Islands","gb"},{"Chatham Islands","nz"},
            {"Chesterfield Islands","nc"},{"Christmas Island","au"},{"Clipperton Island","fr"},
            {"Cocos (Keeling) Islands","au"},{"Cocos Island","cr"},{"Crozet Island","fr"},
            {"DPR of Korea","kp"},{"Dem. Rep. of the Congo","cd"},{"Desecheo Island","pr"},
            {"Ducie Island","gb"},{"Easter Island","cl"},{"Eastern Kiribati","ki"},
            {"European Turkey","tr"},{"Falkland Islands","fk"},{"Faroe Islands","fo"},
            {"Galapagos Islands","ec"},{"Glorioso Islands","fr"},{"Heard Island","au"},
            {"Johnston Island","us"},{"Juan Fernandez Islands","cl"},{"Kerguelen Islands","fr"},
            {"Kermadec Islands","nz"},{"Kingdom of Eswatini","sz"},{"Kure Island","us"},
            {"Kyrgyzstan","kg"},{"Lakshadweep Islands","in"},{"Lord Howe Island","au"},
            {"Macquarie Island","au"},{"Madeira Islands","pt"},{"Malpelo Island","co"},
            {"Mariana Islands","mp"},{"Marquesas Islands","fr"},{"Marshall Islands","mh"},
            {"Midway Island","us"},{"N.Z. Subantarctic Is.","nz"},{"Navassa Island","us"},
            {"Norfolk Island","nf"},{"North Cook Islands","ck"},{"North Macedonia","mk"},
            {"Palmyra & Jarvis Islands","us"},{"Peter 1 Island","no"},{"Pitcairn Island","gb"},
            {"Pr. Edward & Marion Is.","za"},{"Pratas Island","tw"},{"Republic of Korea","kr"},
            {"Republic of South Sudan","ss"},{"Republic of the Congo","cg"},{"Reunion Island","re"},
            {"Revillagigedo","mx"},{"Rodriguez Island","mu"},{"Rotuma Island","fj"},
            {"Sable Island","ca"},{"Samoa","ws"},{"Shetland Islands","gb"},{"Sicily","it"},
            {"Sint Maarten","sx"},{"Solomon Islands","sb"},{"South Cook Islands","ck"},
            {"South Georgia Island","gb"},{"South Orkney Islands","gb"},{"South Sandwich Islands","gb"},
            {"South Shetland Islands","gb"},{"Sov Mil Order of Malta","it"},{"Spratly Islands","ph"},
            {"St. Barthelemy","fr"},{"St. Martin","fr"},{"St. Paul Island","ca"},
            {"St. Peter & St. Paul","br"},{"Swains Island","us"},{"Timor - Leste","tl"},
            {"Tokelau Islands","nz"},{"Trindade & Martim Vaz","br"},{"Tristan da Cunha & Gough","gb"},
            {"Tromelin Island","fr"},{"Turks & Caicos Islands","tc"},{"UK Base Areas on Cyprus","cy"},
            {"US Virgin Islands","vi"},{"United States","us"},{"Vatican City","va"},
            {"Vienna Intl Ctr","un"},{"Wake Island","us"},{"Wallis & Futuna Islands","wf"},
            {"Western Kiribati","ki"},{"Willis Island","au"},
            // DELETED COUNTRIES (his request, 2026-12-21). An old state with a flag of its own uses
            // that flag, taken from Wikimedia Commons (files starting with x, plus an for the Netherlands
            // Antilles). An island, reef or region that belonged to a country uses that country's flag.
            // Palestine (deleted) is left without one on purpose.
            {"Abu Ail Is","ye"},{"Aldabra","sc"},{"Bajo Nuevo","co"},
            {"Blenheim Reef","gb"},{"Bonaire, Curacao (Neth Antilles)","an"},{"British North Borneo","xnb"},
            {"British Somaliland","xbs"},{"Canal Zone","xcz"},{"Celebe & Molucca Islands","id"},
            {"Comoro Islands","km"},{"Czechoslovakia","cz"},{"Damao, Diu","in"},
            {"Desroches","sc"},{"Farquhar","sc"},{"French Equatorial Africa","fr"},
            {"French India","fr"},{"French Indo-China","fr"},{"French West Africa","fr"},
            {"German Democratic Republic","xdd"},{"Germany","de"},{"Geyser Reef","fr"},
            {"Goa","in"},{"Gold Coast Togoland","gh"},{"Ifni","es"},
            {"Italian Somali","it"},{"Java","id"},{"Kamaran Islands","ye"},
            {"Karelo-Finn Rep","xkf"},{"Kingman Reef","us"},{"Kuria Muria Island","om"},
            {"Kuwait/Saudi Arabia Neut. Zone","kw"},{"Malaya","my"},{"Malyj Vysotskij Island","ru"},
            {"Manchuria","cn"},{"Minerva Reef","to"},{"Netherlands Borneo","nl"},
            {"Netherlands New Guinea","nl"},{"Newfoundland Labrador","ca"},{"Okinawa","jp"},
            {"Okino Tori-Shima","jp"},{"Papua Terr","pg"},{"Penguin Islands","za"},
            {"People's Dem Rep Of Yemen","xsy"},{"Portuguese Timor","pt"},{"Ruanda-Urundi","be"},
            {"Saar","xsa"},{"Sarawak","my"},{"Saudi Arabia/Iraq Neut Zone","sa"},
            {"Serrana Bank & Roncador Cay","co"},{"Sikkim","in"},{"Sint Maarten, Saba, St Eustatius","an"},
            {"Southern Sudan","sd"},{"Sumatra","id"},{"Swan Island","hn"},
            {"Tangier","ma"},{"Terr New Guinea","pg"},{"Tibet","cn"},
            {"Trieste","it"},{"Walvis Bay","za"},{"Yemen Arab Republic","xny"},
            {"Zanzibar","tz"},
        };

        // Puts the country's number in the small box beside its name. Blank for 0: a contact that belongs
        // to no entity has no number, and a "0" in that box would read as a country numbered zero.
        private void ShowDxccCode(int code)
        {
            if (TB_DxccCode == null) return;
            TB_DxccCode.Text = code > 0 ? code.ToString() : string.Empty;
        }

        // The ADIF entity number for a callsign worked on a given date - the country's identity, stored
        // with the QSO so nothing downstream has to work it out from the name again. 0 when it cannot be
        // known, or when the contact belongs to no entity at all (a station at sea counts for nobody).
        internal static int EntityCodeForCall(string call, string adifDate)
        {
            if (string.IsNullOrWhiteSpace(call)) return 0;
            try
            {
                DXCC d = CountryLookup.Shared.Resolve(call.Trim(), CountryLookup.QsoDate(adifDate));
                if (d == null || !d.IsDxccEntity) return 0;
                return d.DxccCode > 0 ? d.DxccCode : CountryLookup.Shared.EntityCodeForCountry(d.Name);
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); return 0; }
        }

        // ── THE COUNTRY BOX ─────────────────────────────────────────────────────────────────────
        //
        // The country is normally worked out from the callsign, and that answer is right nearly every
        // time. Nearly. A DXpedition on a callsign no database knows yet, a station whose prefix was
        // reassigned last month - somebody has to be able to say what country this contact really was.
        //
        // It was a free text box, so he could. But then the flag beside it and the entity number after
        // it went on showing what the CALLSIGN said, and the QSO was saved with a name from one place
        // and a number from another. The box now offers the countries themselves: what he picks is a
        // real entity, and its name, its flag and its number are set from that one choice.

        // Every DXCC entity there is, not only the ones this log has worked - the whole point of typing
        // here is a country the program did not work out for itself.
        private System.Windows.Data.ListCollectionView _dxccView;
        private string _dxccFilter = string.Empty;

        // THE NUMBER OF THE COUNTRY HE CHOSE BY HAND, 0 when he has not chosen one.
        //
        // Saving a QSO works the entity number out from the callsign, deliberately: the name is words
        // and the number is the identity, and the identity should not depend on how a country happens
        // to be spelled. But a country chosen here IS the operator overruling the callsign, and the
        // callsign winning anyway would leave the log saying one country and counting as another - the
        // very fault the Log Fixer exists to find. So his choice is remembered until the callsign is
        // resolved again, which is to say until the contact he chose it for is over.
        private int _countryPickedCode;

        // BUILT THE FIRST TIME THE BOX IS USED, not at startup. It is some four hundred entities and a
        // flag apiece, and the great majority of contacts never touch this box at all - the callsign
        // answers for them. Nobody should pay for it while waiting for the program to open.
        private void EnsureCountryList()
        {
            if (_dxccView == null) BuildCountryList();
        }

        private void CB_DXCC_DropDownOpened(object sender, EventArgs e)
        {
            EnsureCountryList();
        }

        private void BuildCountryList()
        {
            try
            {
                var items = CountryLookup.Shared.AllEntities()
                    .Select(e => (e.Name ?? string.Empty).Trim())
                    .Where(n => n.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                    .Select(n => new SearchCountryItem(n))
                    .ToList();

                if (items.Count == 0) return;   // no country database yet: leave it a plain typing box

                _dxccView = new System.Windows.Data.ListCollectionView(items);
                _dxccView.Filter = o =>
                {
                    if (_dxccFilter.Length == 0) return true;
                    var item = (SearchCountryItem)o;
                    int code; string name;
                    SearchWindow.ReadCountryText(_dxccFilter, out code, out name);

                    // BEGINS WITH, never contains. "Ir" must offer Iran, Iraq and Ireland - not every
                    // country with an "ir" buried in it, which is a list nobody can read down.
                    if (code > 0 && name.Length > 0) return item.Code == code;   // already picked
                    if (code > 0) return item.CodeText.StartsWith(code.ToString(CultureInfo.InvariantCulture),
                                                                  StringComparison.Ordinal);
                    return item.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase);
                };
                CB_DXCC.ItemsSource = _dxccView;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // KeyUp, because it arrives from the inner text box AFTER the character is in it - so the list
        // is filtered on what is now on screen rather than on what was there a keystroke ago.
        private void CB_DXCC_KeyUp(object sender, System.Windows.Input.KeyEventArgs e)
        {
            EnsureCountryList();
            if (_dxccView == null) return;

            switch (e.Key)
            {
                // The keys that MOVE through the list or leave it, rather than adding to what is typed.
                // Filtering on these would rebuild the list under the very row he is walking down.
                case System.Windows.Input.Key.Enter:
                case System.Windows.Input.Key.Escape:
                case System.Windows.Input.Key.Tab:
                case System.Windows.Input.Key.Up:
                case System.Windows.Input.Key.Down:
                case System.Windows.Input.Key.Left:
                case System.Windows.Input.Key.Right:
                case System.Windows.Input.Key.LeftCtrl:  case System.Windows.Input.Key.RightCtrl:
                case System.Windows.Input.Key.LeftShift: case System.Windows.Input.Key.RightShift:
                case System.Windows.Input.Key.LeftAlt:   case System.Windows.Input.Key.RightAlt:
                case System.Windows.Input.Key.LWin:      case System.Windows.Input.Key.RWin:
                    return;
            }

            try
            {
                _dxccFilter = CB_DXCC.Text ?? string.Empty;
                _dxccView.Refresh();
                // Only while something is typed. An empty box dropping the whole world open the moment
                // it is rubbed out is a list in the way of the next thing he wants to do.
                CB_DXCC.IsDropDownOpen = _dxccFilter.Length > 0;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // HIS CHOICE, APPLIED TO ALL THREE PLACES AT ONCE. The name in the box, the flag beside it and
        // the number after it come from the one entity he picked, so they cannot disagree.
        private void CB_DXCC_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            var picked = CB_DXCC.SelectedItem as SearchCountryItem;
            if (picked == null) return;

            try
            {
                _dxccFilter = string.Empty;
                if (_dxccView != null) _dxccView.Refresh();

                Country = picked.Name;
                UpdateCountryFlag(picked.Name);
                ShowDxccCode(picked.Code);
                _countryPickedCode = picked.Code;

                // AND EVERYTHING THAT HANGS OFF THE COUNTRY. The continent and the zones came from the
                // callsign, and he has just said the callsign was wrong about the country - so leaving
                // them would log a contact whose continent belongs to one country and whose name belongs
                // to another.
                //
                // These are the ENTITY's zones, which is all a country by itself can tell you: a station
                // in the United States may be in CQ 3, 4 or 5, and cty.dat names one of them. A later
                // QRZ.com lookup still overrides them as it always did, and both stay editable.
                DXCC entity = CountryLookup.Shared.EntityDetails(picked.Code);
                if (entity != null)
                {
                    if (!string.IsNullOrEmpty(entity.Continent) &&
                        !string.Equals(entity.Continent, "XX", StringComparison.OrdinalIgnoreCase))
                        Continent = entity.Continent;
                    if (entity.CqZone > 0) TB_CQZone.Text = entity.CqZone.ToString(CultureInfo.InvariantCulture);
                    if (entity.ItuZone > 0) TB_ITUZone.Text = entity.ItuZone.ToString(CultureInfo.InvariantCulture);
                }
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void UpdateCountryFlag(string countryName)
        {
            if (string.IsNullOrWhiteSpace(countryName))
            {
                Img_CountryFlag.Visibility = Visibility.Collapsed;
                L_CountryLabel.Visibility = Visibility.Visible;
                return;
            }
            if (DxccNameToIso.TryGetValue(countryName, out string isoCode))
            {
                try
                {
                    var uri = new Uri($"pack://application:,,,/Images/flags/{isoCode}.png", UriKind.Absolute);
                    Img_CountryFlag.Source = new System.Windows.Media.Imaging.BitmapImage(uri);
                    Img_CountryFlag.ToolTip = countryName;
                    Img_CountryFlag.Visibility = Visibility.Visible;
                    L_CountryLabel.Visibility = Visibility.Collapsed;
                    return;
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }
            Img_CountryFlag.Visibility = Visibility.Collapsed;
            L_CountryLabel.Visibility = Visibility.Visible;
        }
    }
}

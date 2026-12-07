using System.Configuration;

namespace HolyLogger.Tests
{
    // A bool or number never changed was saved as "" - in settings.json and in the profile - and at
    // every start the profile skipped it with "is not a valid value for Boolean" (2026-12-07).
    public static class SettingsEmptyValueTests
    {
        private static SettingsProperty Prop(string name, System.Type type, string def)
        {
            return new SettingsProperty(name) { PropertyType = type, DefaultValue = def, SerializeAs = SettingsSerializeAs.String };
        }

        [Test] public static void A_setting_not_in_the_file_reads_as_its_default_text()
        {
            Check.Equal("False", SharedSettingsProvider.StoredOrDefault(Prop("TopmostCwDecoder", typeof(bool), "False"), null), "missing bool");
            Check.Equal("5", SharedSettingsProvider.StoredOrDefault(Prop("SplitLeaveKhz", typeof(int), "5"), ""), "an empty number already stored is read as missing");
            Check.Equal("True", SharedSettingsProvider.StoredOrDefault(Prop("X", typeof(bool), "False"), "True"), "a stored value wins");
            Check.Equal("", SharedSettingsProvider.StoredOrDefault(Prop("Name", typeof(string), "abc"), ""), "an empty TEXT setting stays empty");
        }

        [Test] public static void A_never_changed_number_is_saved_as_text_not_empty()
        {
            var v = new SettingsPropertyValue(Prop("SplitLeaveKhz", typeof(int), "5"));   // no text, as the provider used to leave it
            Check.Equal("5", SharedSettingsProvider.SerializedText(v), "the default, as text");

            var b = new SettingsPropertyValue(Prop("ClusterAlertDxpedition", typeof(bool), "True"));
            b.PropertyValue = false;
            Check.Equal("False", SharedSettingsProvider.SerializedText(b), "a changed bool");
        }
    }
}

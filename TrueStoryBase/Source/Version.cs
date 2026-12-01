namespace TrueStory
{
    public class Version
    {
        public const int Major = 0;
        public const int Minor = 14;
        public const int Patch = 1;

        public const string Alias = "Deshacer y rehacer";

        public static string GetVersion(bool includeAlias = true)
        {
            return "v" + Major + "." + Minor + "." + Patch + (includeAlias ? " [" + Alias + "]" : "");
        }

    }
}

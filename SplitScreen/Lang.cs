using Verse;

namespace SplitScreen;

/// The mod's texts, in the game's language. They are in Languages/, and English stands in for what a language doesn't have.
internal static class Lang {
    public static string T(string key) {
        string full = "SplitScreen_" + key;
        // Whoever prefers the mod's text in English gets it from the English file. The game's translations are left alone.
        if (Settings.Cur.english && LanguageDatabase.defaultLanguage.TryGetTextFromKey(full, out var english)) return english.ToString();
        return full.Translate().ToString();
    }
    public static string T(string key, params object[] args) => string.Format(T(key), args);
}

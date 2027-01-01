using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace SplitScreen;

/// The on-screen keyboard for a controller. What it types goes to the text field that has the focus.
public sealed class Typing {
    private readonly Keyboards.Page[] pages = Keyboards.For(LanguageDatabase.activeLanguage.folderName);
    private int page, x = 4, y = 2; private bool shift;
    private char last; // what was typed last, which a Korean letter or a mark may still change

    private string[] Rows => shift ? pages[page].Shifted : pages[page].Keys;
    private int Columns => Rows.Max(r => r.Length);
    public int Pages => pages.Length;
    public string ShiftName => pages[page].ShiftName ?? Lang.T("Capitals");

    /// False when done.
    public bool Drive(Player p, PadState s, Btn pressed) {
        var d = Pads.Step(p, s);
        if (d != Vector2.zero) {
            y = (y + (int) d.y + Rows.Length) % Rows.Length;
            x = Math.Min(x, Rows[y].Length - 1);
            x = (x + (int) d.x + Rows[y].Length) % Rows[y].Length;
            SoundDefOf.Mouseover_Standard.PlayOneShotOnCamera();
        }
        if ((pressed & Btn.A) != 0) { Press(p, Rows[y][x]); if (pages[page].ShiftName == null || pages[page].ShiftOnce) shift = false; }
        if ((pressed & Btn.Y) != 0) { Send(p, ' '); last = '\0'; }
        if ((pressed & Btn.X) != 0) { Delete(p); last = '\0'; }
        if ((pressed & Btn.LB) != 0) shift = !shift;
        if ((pressed & Btn.RB) != 0 && Pages > 1) { page = (page + 1) % Pages; shift = false; y = Math.Min(y, Rows.Length - 1); x = Math.Min(x, Rows[y].Length - 1); }
        return (pressed & (Btn.B | Btn.Start)) == 0;
    }

    private void Press(Player p, char key) {
        var (replaces, text) = Keyboards.Combine(last, key);
        if (text.Length > 0) {
            if (replaces) Delete(p);
            foreach (char c in text) Send(p, c);
            last = text[^1];
        }
        SoundDefOf.Click.PlayOneShotOnCamera();
    }

    private static void Send(Player p, char c) => p.Gui.Keys.Enqueue((KeyCode.None, c));
    private static void Delete(Player p) => p.Gui.Keys.Enqueue((KeyCode.Backspace, '\0'));

    public void Draw(Player p) {
        const float k = 34, gap = 4; var rows = Rows;
        float w = Columns * (k + gap) + 16, h = rows.Length * (k + gap) + 16;
        var focus = p.Pointer.Pos.y / Prefs.UIScale;
        var r = new Rect((UI.screenWidth - w) / 2, focus < UI.screenHeight * 0.5f ? UI.screenHeight - h - 45 : 10, w, h);
        GUI.color = new Color(0.08f, 0.09f, 0.11f, 0.97f); GUI.DrawTexture(r, BaseContent.WhiteTex);
        GUI.color = p.Color; Widgets.DrawBox(r);
        Text.Font = GameFont.Small; Text.Anchor = TextAnchor.MiddleCenter;
        for (int j = 0; j < rows.Length; j++) for (int i = 0; i < rows[j].Length; i++) {
            var c = new Rect(r.x + 10 + i * (k + gap), r.y + 10 + j * (k + gap), k, k);
            GUI.color = i == x && j == y ? p.Color : new Color(0.2f, 0.22f, 0.26f); GUI.DrawTexture(c, BaseContent.WhiteTex);
            GUI.color = i == x && j == y ? Color.black : Color.white; Widgets.Label(c, Keyboards.Shown(rows[j][i]));
        }
        Text.Font = GameFont.Small; Text.Anchor = TextAnchor.UpperLeft; GUI.color = Color.white;
    }
}

/// The letters of the game's languages. Chinese has the Latin ones only: its characters need an input method.
internal static class Keyboards {
    public sealed class Page {
        public string[] Keys, Shifted;
        public string ShiftName;  // if shift does something else than capitals
        public bool ShiftOnce;    // and still only for one letter
    }

    private static readonly string[] qwerty = { "1234567890", "qwertyuiop", "asdfghjkl'", "zxcvbnm,.-" }, symbols = { "!?@#%&*()=", "QWERTYUIOP", "ASDFGHJKL\"", "ZXCVBNM;:_" };

    /// Marks that go onto the letter typed last: Vietnamese tones, and the Japanese voicing marks and small kana.
    private const char Acute = '\u0301', Grave = '\u0300', Hook = '\u0309', Tilde = '\u0303', Dot = '\u0323', Voiced = '\u3099', Half = '\u309A', Small = '小';

    private static readonly Dictionary<string, string> accents = new() {
        ["Catalan"] = "àçéèíïóòúü·", ["Czech"] = "áčďéěíňóřšťúůýž", ["Danish"] = "æøåé", ["Dutch"] = "éëèïíöóü", ["Estonian"] = "äöõüšž", ["Finnish"] = "äöåšž",
        ["French"] = "éèêëàâçîïôùûüœ", ["German"] = "äöüß", ["Hungarian"] = "áéíóöőúüű", ["Italian"] = "àèéìíòóù", ["Norwegian"] = "æøåéèòô", ["Polish"] = "ąćęłńóśźż",
        ["Portuguese"] = "áâãàçéêíóôõú", ["PortugueseBrazilian"] = "áâãàçéêíóôõú", ["Romanian"] = "ăâîșț", ["Slovak"] = "áäčďéíĺľňóôŕšťúýž",
        ["Spanish"] = "áéíóúüñ¿¡", ["SpanishLatin"] = "áéíóúüñ¿¡", ["Swedish"] = "åäöé", ["Turkish"] = "çğıiöşü",
    };

    /// By the name of the language's folder, such as "German (Deutsch)".
    public static Page[] For(string language) {
        string name = language.Split(' ')[0];
        var latin = new Page { Keys = qwerty, Shifted = symbols };
        switch (name) {
            case "Russian": return new[] { Letters("1234567890-=", "йцукенгшщзхъ", "фывапролджэё", "ячсмитьбю.,'"), latin };
            case "Ukrainian": return new[] { Letters("1234567890-=", "йцукенгшщзхї", "фівапролджєґ", "ячсмитьбю.,'"), latin };
            case "Greek": return new[] { Letters("1234567890", ";ςερτυθιοπ", "ασδφγηξκλ'", "ζχψωβνμ,.-", "άέήίόύώϊϋΐ"), latin };
            case "Japanese": return new[] { new Page { ShiftName = "カタカナ・ひらがな", Keys = Kana(0), Shifted = Kana('ア' - 'あ') }, latin };
            case "Korean": return new[] { new Page { ShiftName = "ㄲㄸㅃ", ShiftOnce = true,
                Keys = new[] { "1234567890", "ㅂㅈㄷㄱㅅㅛㅕㅑㅐㅔ", "ㅁㄴㅇㄹㅎㅗㅓㅏㅣ", "ㅋㅌㅊㅍㅠㅜㅡ,.-" },
                Shifted = new[] { "!?@#%&*()=", "ㅃㅉㄸㄲㅆㅛㅕㅑㅒㅖ", "ㅁㄴㅇㄹㅎㅗㅓㅏㅣ", "ㅋㅌㅊㅍㅠㅜㅡ;:_" } }, latin };
            case "Vietnamese": return new[] { Extended("ăâđêôơư" + Acute + Grave + Hook + Tilde + Dot, CultureInfo.InvariantCulture) };
        }
        if (!accents.TryGetValue(name, out var more)) return new[] { latin };
        return new[] { Extended(more, name == "Turkish" ? CultureInfo.GetCultureInfo("tr-TR") : CultureInfo.InvariantCulture) };
    }

    private static string Upper(string s, CultureInfo c) => new(s.Select(x => c.Name == "tr-TR" && x == 'i' ? 'İ' : char.ToUpper(x, c)).ToArray());

    private static Page Letters(params string[] rows) {
        var big = rows.Select(r => Upper(r, CultureInfo.InvariantCulture)).ToArray();
        big[0] = rows[0].Length > 10 ? "!?\"№;%:*()_+" : "!?@#%&*()=";
        return new Page { Keys = rows, Shifted = big };
    }

    /// QWERTY and rows with the letters that it lacks.
    private static Page Extended(string more, CultureInfo c) {
        var rows = Enumerable.Range(0, (more.Length + 9) / 10).Select(i => more.Substring(i * 10, Math.Min(10, more.Length - i * 10))).ToArray();
        var big = symbols.ToArray();
        if (c.Name == "tr-TR") big[1] = "QWERTYUİOP";
        return new Page { Keys = qwerty.Concat(rows).ToArray(), Shifted = big.Concat(rows.Select(r => Upper(r, c))).ToArray() };
    }

    private static string[] Kana(int shift) => new[] { "あいうえおかきくけこ", "さしすせそたちつてと", "なにぬねのはひふへほ", "まみむめもやゆよわを", "らりるれろん\u3099\u309A小ー" }
        .Select(r => new string(r.Select(c => c >= 'ぁ' && c <= 'ゖ' ? (char) (c + shift) : c).ToArray())).ToArray();

    public static string Shown(char key) => key switch {
        Acute or Grave or Hook or Tilde or Dot => "◌" + key, Voiced => "゛", Half => "゜", _ => key.ToString() };

    /// What a key does after the character typed last: the text to type, and whether it takes that character's place.
    public static (bool replaces, string text) Combine(char last, char key) {
        if (key is Acute or Grave or Hook or Tilde or Dot or Voiced or Half) {
            var joined = last == '\0' ? "" : (last.ToString() + key).Normalize(NormalizationForm.FormC);
            return joined.Length == 1 ? (true, joined) : (false, "");
        }
        if (key == Small) {
            const string large = "あいうえおつやゆよわアイウエオツヤユヨワ", small = "ぁぃぅぇぉっゃゅょゎァィゥェォッャュョヮ";
            int i = large.IndexOf(last), j = small.IndexOf(last);
            return i >= 0 ? (true, small[i].ToString()) : j >= 0 ? (true, large[j].ToString()) : (false, "");
        }
        return Hangul(last, key) is { } h ? (true, h) : (false, key.ToString());
    }

    // Korean letters are put together into blocks of a first consonant, a vowel and maybe a last consonant.
    private const string First = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ", Vowel = "ㅏㅐㅑㅒㅓㅔㅕㅖㅗㅘㅙㅚㅛㅜㅝㅞㅟㅠㅡㅢㅣ", Last = " ㄱㄲㄳㄴㄵㄶㄷㄹㄺㄻㄼㄽㄾㄿㅀㅁㅂㅄㅅㅆㅇㅈㅊㅋㅌㅍㅎ";
    private static readonly string[] vowelPairs = { "ㅗㅏㅘ", "ㅗㅐㅙ", "ㅗㅣㅚ", "ㅜㅓㅝ", "ㅜㅔㅞ", "ㅜㅣㅟ", "ㅡㅣㅢ" }, lastPairs = { "ㄱㅅㄳ", "ㄴㅈㄵ", "ㄴㅎㄶ", "ㄹㄱㄺ", "ㄹㅁㄻ", "ㄹㅂㄼ", "ㄹㅅㄽ", "ㄹㅌㄾ", "ㄹㅍㄿ", "ㄹㅎㅀ", "ㅂㅅㅄ" };
    private static char Block(int first, int vowel, int final) => (char) ('가' + (first * 21 + vowel) * 28 + final);
    private static char Pair(string[] pairs, char a, char b) => pairs.FirstOrDefault(p => p[0] == a && p[1] == b) is { } p ? p[2] : '\0';

    /// What takes the place of the character typed last, or null if the letter just follows it.
    private static string Hangul(char last, char key) {
        int v = Vowel.IndexOf(key);
        if (First.IndexOf(last) is >= 0 and var alone) return v >= 0 ? Block(alone, v, 0).ToString() : null;
        if (last < '가' || last > '힣') return null;
        int n = last - '가', first = n / 588, vowel = n % 588 / 28, final = n % 28;
        if (v >= 0) {
            if (final == 0) { var both = Pair(vowelPairs, Vowel[vowel], key); return both == '\0' ? null : Block(first, Vowel.IndexOf(both), 0).ToString(); }
            // The last consonant, or the second of two, begins the next block.
            var two = lastPairs.FirstOrDefault(p => p[2] == Last[final]);
            char goes = two?[1] ?? Last[final]; int stays = two == null ? 0 : Last.IndexOf(two[0]);
            int next = First.IndexOf(goes);
            return next < 0 ? null : new string(new[] { Block(first, vowel, stays), Block(next, v, 0) });
        }
        int f = final == 0 ? Last.IndexOf(key) : Last.IndexOf(Pair(lastPairs, Last[final], key));
        return f > 0 ? Block(first, vowel, f).ToString() : null;
    }
}

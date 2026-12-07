using System.Globalization;

namespace CrispRun.Plugins;

internal static class EmojiPlugin
{
    private sealed record EmojiItem(string Emoji, string Name, string[] Keywords);

    private static readonly EmojiItem[] Items =
    [
        new("😀", "grinning face", new[] { "smile", "happy", "grin" }),
        new("😃", "smiling face", new[] { "smile", "happy", "joy" }),
        new("😁", "beaming face", new[] { "smile", "happy", "grin" }),
        new("😂", "tears of joy", new[] { "laugh", "joy", "funny" }),
        new("🤣", "rolling on floor laughing", new[] { "laugh", "rofl", "funny" }),
        new("😊", "smiling face with smiling eyes", new[] { "smile", "blush", "happy" }),
        new("😍", "heart eyes", new[] { "love", "heart", "crush" }),
        new("😘", "face blowing a kiss", new[] { "kiss", "love" }),
        new("😎", "smiling face with sunglasses", new[] { "cool", "sunglasses" }),
        new("🤔", "thinking face", new[] { "think", "hmm", "consider" }),
        new("😢", "crying face", new[] { "sad", "cry", "tear" }),
        new("😭", "loudly crying face", new[] { "sad", "cry", "sob" }),
        new("😡", "pouting face", new[] { "angry", "mad" }),
        new("👍", "thumbs up", new[] { "yes", "ok", "approve", "like", "good" }),
        new("👎", "thumbs down", new[] { "no", "disapprove", "bad" }),
        new("👏", "clapping hands", new[] { "clap", "applause", "bravo" }),
        new("🙏", "folded hands", new[] { "pray", "thanks", "please", "namaste" }),
        new("💪", "flexed biceps", new[] { "strong", "muscle", "power" }),
        new("❤️", "red heart", new[] { "love", "heart", "red" }),
        new("🧡", "orange heart", new[] { "love", "heart", "orange" }),
        new("💛", "yellow heart", new[] { "love", "heart", "yellow" }),
        new("💚", "green heart", new[] { "love", "heart", "green" }),
        new("💙", "blue heart", new[] { "love", "heart", "blue" }),
        new("💜", "purple heart", new[] { "love", "heart", "purple" }),
        new("🖤", "black heart", new[] { "love", "heart", "black" }),
        new("🔥", "fire", new[] { "hot", "fire", "flame", "lit" }),
        new("✨", "sparkles", new[] { "sparkle", "magic", "shine" }),
        new("⭐", "star", new[] { "star", "favorite" }),
        new("✅", "check mark button", new[] { "check", "done", "yes", "ok" }),
        new("❌", "cross mark", new[] { "no", "wrong", "delete", "x" }),
        new("⚠️", "warning", new[] { "warning", "caution", "alert" }),
        new("💡", "light bulb", new[] { "idea", "bulb", "tip" }),
        new("🚀", "rocket", new[] { "rocket", "launch", "fast", "ship" }),
        new("🐛", "bug", new[] { "bug", "debug", "insect" }),
        new("💻", "laptop", new[] { "laptop", "computer", "dev", "code" }),
        new("⌨️", "keyboard", new[] { "keyboard", "type", "input" }),
        new("🖱️", "computer mouse", new[] { "mouse", "click" }),
        new("📁", "file folder", new[] { "folder", "file", "directory" }),
        new("📄", "page facing up", new[] { "document", "file", "page" }),
        new("🔍", "magnifying glass tilted left", new[] { "search", "find", "magnify" }),
        new("🔗", "link", new[] { "link", "url", "chain" }),
        new("📋", "clipboard", new[] { "clipboard", "paste", "copy" }),
        new("📌", "pushpin", new[] { "pin", "mark" }),
        new("📎", "paperclip", new[] { "attach", "clip" }),
        new("✏️", "pencil", new[] { "edit", "pencil", "write" }),
        new("📝", "memo", new[] { "note", "memo", "write" }),
        new("🔔", "bell", new[] { "bell", "notify", "alert" }),
        new("🎉", "party popper", new[] { "party", "celebrate", "tada" }),
        new("🎯", "direct hit", new[] { "target", "goal", "bullseye" }),
        new("☕", "hot beverage", new[] { "coffee", "tea", "drink" }),
        new("🍕", "pizza", new[] { "pizza", "food" }),
        new("🍀", "four leaf clover", new[] { "luck", "clover" }),
        new("💯", "hundred points", new[] { "100", "perfect", "score" }),
        new("🤝", "handshake", new[] { "handshake", "deal", "agree" }),
        new("👀", "eyes", new[] { "eyes", "look", "see" }),
        new("🫡", "saluting face", new[] { "salute", "ok", "respect" }),
    ];

    public static List<SearchResult> TryMatch(string query)
    {
        var results = new List<SearchResult>(8);
        if (string.IsNullOrWhiteSpace(query)) return results;

        var q = query.Trim();
        string term;

        // Trigger: "emoji ..." or ":..."
        if (q.Equals("emoji", StringComparison.OrdinalIgnoreCase))
        {
            term = string.Empty;
        }
        else if (q.StartsWith("emoji ", StringComparison.OrdinalIgnoreCase))
        {
            term = q.Substring(6).Trim();
        }
        else if (q.StartsWith(":", StringComparison.Ordinal))
        {
            term = q.Length > 1 ? q.Substring(1).Trim() : string.Empty;
        }
        else
        {
            return results;
        }

        if (string.IsNullOrWhiteSpace(term))
        {
            // Show a hint result
            results.Add(new SearchResult
            {
                Title = "Emoji suchen…",
                Subtitle = "Tippe z. B. \"emoji heart\" oder \":fire\" und Enter kopiert das Emoji",
                Kind = ResultKind.Info,
                Score = 300,
                Badge = "emoji"
            });
            return results;
        }

        var t = term.ToLowerInvariant();
        foreach (var item in Items)
        {
            var nameMatch = item.Name.Contains(t, StringComparison.OrdinalIgnoreCase);
            var kwMatch = Array.Exists(item.Keywords, k => k.Contains(t, StringComparison.OrdinalIgnoreCase) || t.Contains(k, StringComparison.OrdinalIgnoreCase));
            if (!nameMatch && !kwMatch) continue;

            var emojiCopy = item.Emoji;
            results.Add(new SearchResult
            {
                Title = $"{item.Emoji}  {item.Name}",
                Subtitle = $"Emoji kopieren · Schlüsselwörter: {string.Join(", ", item.Keywords)}",
                Kind = ResultKind.Info,
                Score = 900,
                Badge = "emoji",
                CopyText = emojiCopy,
                Execute = () => CopyToClipboard(emojiCopy)
            });
        }

        return results
            .OrderByDescending(r => r.Score)
            .Take(8)
            .ToList();
    }

    public static void CopyToClipboard(string text)
    {
        try
        {
            var thread = new System.Threading.Thread(() =>
            {
                try { System.Windows.Forms.Clipboard.SetText(text ?? string.Empty); } catch { }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start();
            thread.Join(500);
        }
        catch { }
    }
}

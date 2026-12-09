using System.Globalization;
using System.Text;
using MainframeEngine;
using MainframeEngine.UI;
using MainframeEngine.UI.Rml;

namespace MainframeHarness.Ui;

/// <summary>
/// Highlighting transcript text with the mouse. RmlUi has no document-wide text selection and hit-tests elements,
/// not glyphs, so <see cref="SelectableRml"/> gives every word its own span. A whole word is one element to drag
/// over; the two words the selection ends in are split into one span per letter, which is what makes a selection of
/// a single letter possible without an element per letter in the whole transcript. Cmd+C copies it (<c>edit-copy</c>).
/// </summary>
internal sealed partial class HarnessUi
{
    private readonly List<string> _words = [];
    private RmlElement[] _wordSpans = [];
    private int[] _wordAt = [];
    private string _wordText = "";
    private readonly List<int> _split = [];
    private int _from = -1;
    private int _to = -1;
    private int _litLow = -1;
    private int _litHigh = -1;
    private bool _wordDrag;
    private (int From, int To)? _pendingRange;

    /// <summary>Finds the spans of the transcript just rendered, by their <c>data-w</c> number, and drops the selection.</summary>
    private void IndexWords()
    {
        _from = _to = _litLow = _litHigh = -1;
        _wordDrag = false;
        _split.Clear();
        _wordSpans = new RmlElement[_words.Count];
        _wordAt = new int[_words.Count + 1];
        for (var i = 0; i < _words.Count; i++)
            _wordAt[i + 1] = _wordAt[i] + _words[i].Length;
        _wordText = string.Concat(_words);
        if (_words.Count == 0 || GetElementById("transcript") is not { IsValid: true } transcript)
            return;
        foreach (var span in transcript.Element.QuerySelectorAll(".w"))
            if (int.TryParse(span.GetAttribute("data-w"), CultureInfo.InvariantCulture, out var n) && (uint)n < _wordSpans.Length)
                _wordSpans[n] = span;
        ApplyPendingRange();
    }

    // ── The mouse ────────────────────────────────────────────────────────────

    private void OnWordMouseDown(RmlEvent e)
    {
        _pendingRange = null;
        if (OffsetAt(e) is not { } offset)
        {
            ClearSelection();
            return;
        }

        _from = _to = offset;
        _wordDrag = true;
        LightSelection();
    }

    private void OnWordMouseMove(RmlEvent e)
    {
        if (!_wordDrag || OffsetAt(e) is not { } offset || offset == _to)
            return;
        _to = offset;
        LightSelection();
    }

    /// <summary>Where in the transcript's text the mouse is: the letter of a split word, else the one it is over.</summary>
    private int? OffsetAt(RmlEvent e)
    {
        if (int.TryParse(e.Target.GetAttribute("data-c"), CultureInfo.InvariantCulture, out var letter))
            return letter;
        if (!int.TryParse(e.Target.GetAttribute("data-w"), CultureInfo.InvariantCulture, out var word)
            || (uint)word >= (uint)_wordSpans.Length)
            return null;
        Split(word);
        return LetterAt(word, e.GetParameter("mouse_x", 0));
    }

    /// <summary>The caret nearest <paramref name="x"/> in a word that is already split into letters.</summary>
    private int LetterAt(int word, float x)
    {
        var span = _wordSpans[word];
        for (var i = 0; i < span.ChildCount; i++)
        {
            var box = span.GetChild(i).Bounds;
            if (x < box.X + box.Width / 2)
                return _wordAt[word] + i;
        }

        return _wordAt[word] + Math.Max(0, span.ChildCount);
    }

    // ── Splitting a word into letters ────────────────────────────────────────

    /// <summary>One span per letter, so the selection can end inside this word. The spacing rides on the last one.</summary>
    private void Split(int word)
    {
        if (_split.Contains(word) || _wordSpans[word].IsNull)
            return;
        var text = _words[word];
        var letters = text.TrimEnd().Length;
        if (letters == 0)
            return;
        var sb = new StringBuilder();
        for (var i = 0; i < letters; i++)
            sb.Append("<span class=\"c\" data-c=\"").Append(_wordAt[word] + i).Append("\">")
              .Append(Markup.E(i == letters - 1 ? text[i..] : text[i].ToString())).Append("</span>");
        _wordSpans[word].InnerRml = sb.ToString();
        _split.Add(word);
    }

    private void Unsplit(int word)
    {
        if (!_split.Remove(word) || _wordSpans[word].IsNull)
            return;
        _wordSpans[word].InnerRml = Markup.E(_words[word]);
    }

    // ── Showing the selection ────────────────────────────────────────────────

    private void ClearSelection()
    {
        for (var i = _litLow; _litLow >= 0 && i <= _litHigh; i++)
            Light(i, false);
        for (var i = _split.Count - 1; i >= 0; i--)
            Unsplit(_split[i]);
        _from = _to = _litLow = _litHigh = -1;
    }

    /// <summary>
    /// Marks the selection: whole words in the middle, letter by letter in the two words it ends in. Only the words
    /// whose state changed are touched, so dragging over a long transcript stays cheap.
    /// </summary>
    private void LightSelection()
    {
        var low = Math.Min(_from, _to);
        var high = Math.Max(_from, _to);
        var firstWord = WordOf(low);
        var lastWord = WordOf(Math.Max(low, high - 1));
        // The ends are split into letters; everything strictly between them is lit a word at a time.
        var midLow = firstWord + 1;
        var midHigh = lastWord - 1;
        for (var i = _litLow; _litLow >= 0 && i <= _litHigh; i++)
            if (i < midLow || i > midHigh)
                Light(i, false);
        for (var i = midLow; i <= midHigh; i++)
            if (_litLow < 0 || i < _litLow || i > _litHigh)
                Light(i, true);
        _litLow = midLow;
        _litHigh = midHigh;

        for (var i = _split.Count - 1; i >= 0; i--)
            if (_split[i] != firstWord && _split[i] != lastWord)
                Unsplit(_split[i]);
        LightLetters(firstWord, low, high);
        if (lastWord != firstWord)
            LightLetters(lastWord, low, high);
    }

    private void LightLetters(int word, int low, int high)
    {
        if ((uint)word >= (uint)_wordSpans.Length || _wordSpans[word].IsNull)
            return;
        Split(word);
        Light(word, false);
        var span = _wordSpans[word];
        for (var i = 0; i < span.ChildCount; i++)
        {
            var at = _wordAt[word] + i;
            span.GetChild(i).SetClass("sel", at >= low && at < high);
        }
    }

    private void Light(int word, bool on)
    {
        if ((uint)word < (uint)_wordSpans.Length && !_wordSpans[word].IsNull)
            _wordSpans[word].SetClass("sel", on);
    }

    /// <summary>The word an offset falls in.</summary>
    private int WordOf(int offset)
    {
        var found = Array.BinarySearch(_wordAt, 0, _words.Count, offset);
        return found >= 0 ? found : Math.Max(0, ~found - 1);
    }

    // ── Copying ──────────────────────────────────────────────────────────────

    /// <summary>The highlighted text, or null when nothing is highlighted.</summary>
    private string? SelectedText()
    {
        var low = Math.Min(_from, _to);
        var high = Math.Max(_from, _to);
        return low < 0 || high <= low || high > _wordText.Length ? null : _wordText[low..high];
    }

    /// <summary>Copy: the transcript's highlight when it has one, else whatever has the keyboard (the usual Ctrl+C).</summary>
    private void CopySelection()
    {
        if (SelectedText() is { } text && Parent is UiLayer { Server: { } server })
            server.ClipboardText = text;
        else
            SendEditKey(RmlKey.C, RmlKeyModifiers.Ctrl);
    }

    /// <summary>"40-56": highlights a range of the transcript's text without a mouse, for screenshots and checks.</summary>
    private void SelectRange(string? arg)
    {
        if (arg?.Split('-') is not [var from, var to]
            || !int.TryParse(from, CultureInfo.InvariantCulture, out var low)
            || !int.TryParse(to, CultureInfo.InvariantCulture, out var high))
            return;
        _pendingRange = (low, high);
        ApplyPendingRange();
    }

    private void ApplyPendingRange()
    {
        if (_pendingRange is not { } range || range.To > _wordText.Length)
            return;
        (_from, _to) = range;
        LightSelection();
    }
}

using System.Globalization;
using MainframeEngine;
using MainframeEngine.UI;
using MainframeEngine.UI.Rml;

namespace MainframeHarness.Ui;

/// <summary>
/// Highlighting words in the transcript with the mouse. RmlUi has no document-wide text selection and hit-tests
/// elements rather than glyphs, so <see cref="SelectableRml"/> gives every word its own span and a drag marks the
/// range between the word pressed and the word under the cursor. Cmd+C copies it (see the <c>edit-copy</c> action).
/// </summary>
internal sealed partial class HarnessUi
{
    private readonly List<string> _words = [];
    private RmlElement[] _wordSpans = [];
    private int _wordAnchor = -1;
    private int _wordFocus = -1;
    private int _litLow = -1;
    private int _litHigh = -1;
    private bool _wordDrag;

    /// <summary>Finds the spans of the transcript just rendered, by their <c>data-w</c> number, and drops the selection.</summary>
    private void IndexWords()
    {
        _wordAnchor = _wordFocus = _litLow = _litHigh = -1;
        _wordDrag = false;
        _wordSpans = new RmlElement[_words.Count];
        if (_words.Count == 0 || GetElementById("transcript") is not { IsValid: true } transcript)
            return;
        foreach (var span in transcript.Element.QuerySelectorAll(".w"))
            if (int.TryParse(span.GetAttribute("data-w"), CultureInfo.InvariantCulture, out var n) && (uint)n < _wordSpans.Length)
                _wordSpans[n] = span;
        ApplyPendingWords();
    }

    private static int? WordAt(RmlEvent e) =>
        int.TryParse(e.Target.GetAttribute("data-w"), CultureInfo.InvariantCulture, out var n) ? n : null;

    private void OnWordMouseDown(RmlEvent e)
    {
        _pendingWords = null;
        if (WordAt(e) is not { } word)
        {
            ClearWords();
            return;
        }

        _wordAnchor = _wordFocus = word;
        _wordDrag = true;
        LightWords();
    }

    private void OnWordMouseMove(RmlEvent e)
    {
        if (!_wordDrag || WordAt(e) is not { } word || word == _wordFocus)
            return;
        _wordFocus = word;
        LightWords();
    }

    private void ClearWords()
    {
        if (_litLow < 0)
            return;
        for (var i = _litLow; i <= _litHigh; i++)
            Light(i, false);
        _wordAnchor = _wordFocus = _litLow = _litHigh = -1;
    }

    /// <summary>Marks the words between the anchor and the cursor, touching only the ones whose state changed.</summary>
    private void LightWords()
    {
        var low = Math.Min(_wordAnchor, _wordFocus);
        var high = Math.Max(_wordAnchor, _wordFocus);
        for (var i = _litLow; _litLow >= 0 && i <= _litHigh; i++)
            if (i < low || i > high)
                Light(i, false);
        for (var i = low; i <= high; i++)
            if (_litLow < 0 || i < _litLow || i > _litHigh)
                Light(i, true);
        _litLow = low;
        _litHigh = high;
    }

    private void Light(int word, bool on)
    {
        if ((uint)word < _wordSpans.Length && !_wordSpans[word].IsNull)
            _wordSpans[word].SetClass("sel", on);
    }

    /// <summary>The highlighted words, or null when nothing is highlighted.</summary>
    private string? SelectedWords() =>
        _litLow < 0 || _litHigh >= _words.Count ? null : string.Join(' ', _words.GetRange(_litLow, _litHigh - _litLow + 1));

    /// <summary>Copy: the transcript's highlight when it has one, else whatever has the keyboard (the usual Ctrl+C).</summary>
    private void CopySelection()
    {
        if (SelectedWords() is { } text && Parent is UiLayer { Server: { } server })
            server.ClipboardText = text;
        else
            SendEditKey(RmlKey.C, RmlKeyModifiers.Ctrl);
    }

    /// <summary>"3-9": highlights a range without a mouse, for screenshots and checks. Waits for the words to exist.</summary>
    private void SelectWords(string? arg)
    {
        if (arg?.Split('-') is not [var from, var to]
            || !int.TryParse(from, CultureInfo.InvariantCulture, out var low)
            || !int.TryParse(to, CultureInfo.InvariantCulture, out var high))
            return;
        _pendingWords = (low, high);
        ApplyPendingWords();
    }

    private (int Low, int High)? _pendingWords;

    private void ApplyPendingWords()
    {
        if (_pendingWords is not { } range || range.High >= _wordSpans.Length)
            return;
        (_wordAnchor, _wordFocus) = range;
        LightWords();
    }
}

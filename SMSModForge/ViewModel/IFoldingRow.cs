namespace SMSModForge.ViewModel;

/// <summary>
/// An action's or a condition's row, which says in a sentence what it does and folds away under it (2.0.0). Open until
/// it is folded; how it is folded is the editor's own, never the pack's.
/// </summary>
public interface IFoldingRow
{
    bool IsOpen { get; set; }

    /// <summary>The sentence, its values between <see cref="RowSentences.Open"/> and <see cref="RowSentences.Close"/>.</summary>
    string Sentence { get; }
}

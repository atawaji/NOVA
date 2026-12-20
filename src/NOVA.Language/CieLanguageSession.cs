using CIE.Contracts;
using NOVA.Contracts.Language;

namespace NOVA.Language;

/// <summary>
/// NOVA-side handle for one CIE conversation. All mutable dialogue state lives in
/// the wrapped <see cref="IConversationSession"/>; this type only binds it to the
/// owning service so foreign sessions can be rejected at the NOVA boundary.
/// </summary>
internal sealed class CieLanguageSession : ILanguageSession
{
    internal CieLanguageSession(CieLanguageService owner, string id, IConversationSession inner)
    {
        Owner = owner;
        Id = id;
        Inner = inner;
    }

    public string Id { get; }

    public bool HasPendingQuestion => Inner.HasPendingQuestion;

    internal CieLanguageService Owner { get; }

    internal IConversationSession Inner { get; }

    public void Reset() => Inner.Reset();

    public void Cancel() => Inner.Cancel();

    public override string ToString() => Id;
}

using NovelAgent.Models;

namespace NovelAgent.Services;

public sealed class ChatSessionStore
{
    readonly BookWorkspaceStore _store;

    public ChatSessionStore(BookWorkspaceStore store)
    {
        _store = store;
    }

    public ChatSession Load(string bookId) => _store.LoadChat(bookId);

    public void Save(string bookId, ChatSession session) => _store.SaveChat(bookId, session);
}

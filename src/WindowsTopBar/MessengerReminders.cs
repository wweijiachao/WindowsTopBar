namespace WindowsTopBar;

internal sealed class MessengerReminders
{
    private long _sequence;
    private long _qq;
    private long _weChat;

    public Messenger? Current => _qq > _weChat ? Messenger.QQ : _weChat > 0 ? Messenger.WeChat : null;

    // Zero means acknowledged. Never reuse a sequence after clearing a reminder:
    // a background process snapshot may still refer to the previous flash.
    public long Version(Messenger messenger) => messenger == Messenger.QQ ? _qq : _weChat;

    public void Notify(Messenger messenger)
    {
        if (messenger == Messenger.QQ) _qq = ++_sequence;
        else _weChat = ++_sequence;
    }

    public void Clear(Messenger messenger)
    {
        if (messenger == Messenger.QQ) _qq = 0;
        else _weChat = 0;
    }
}

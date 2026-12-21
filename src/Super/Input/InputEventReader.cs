namespace Super;

/// <summary>Reads the keyboard's and the mouse's waiting events as one line, in the order they happened.</summary>
internal struct InputEventReader(List<KeyEvent> keys, List<MouseEvent> mouse)
{
    private int _key;
    private int _mouse;

    /// <summary>Takes the next event: a key's when <paramref name="key"/> isn't null, or else the mouse's. False at the end, which empties both lists.</summary>
    public bool Next(out KeyEvent? key, out MouseEvent mouseEvent)
    {
        key = null;
        mouseEvent = default;
        bool hasMouse = _mouse < mouse.Count;
        if (_key < keys.Count && (!hasMouse || keys[_key].Order < mouse[_mouse].Order))
        {
            key = keys[_key++];
            return true;
        }

        if (hasMouse)
        {
            mouseEvent = mouse[_mouse++];
            return true;
        }

        keys.Clear();
        mouse.Clear();
        return false;
    }
}

namespace Super;

/// <summary>
/// Which picture cameras draw this frame: those drawn each frame, those whose <see cref="DrawsTo.Every"/> has come
/// round, those asked to with <see cref="CameraPictures.Redraw"/>, and any not drawn yet, at most so many a frame, the
/// longest waiting first.
/// </summary>
internal sealed class PictureTurns
{
    // The frame each picture was drawn in last, or the frame its turns count from, and how many asks that met.
    private readonly Dictionary<TextureRef, (long Frame, int Asks)> _last = [];
    private long _frame;

    /// <summary>
    /// Moves the cameras that draw this frame to the front of <paramref name="shots"/>, at most
    /// <paramref name="most"/>, and gives how many. The ones left out keep what their pictures show.
    /// </summary>
    public int Choose(Span<(Entity Camera, DrawsTo To, Camera Shot)> shots, int most, Content content)
    {
        _frame++;
        Forget(shots.Length, content);
        int due = 0;
        for (int i = 0; i < shots.Length; i++)
        {
            if (Due(shots[i].To))
            {
                (shots[due], shots[i]) = (shots[i], shots[due]);
                due++;
            }
        }

        if (due > most)
        {
            LongestWaitingFirst(shots[..due]);
            due = most;
        }

        for (int i = 0; i < due; i++)
        {
            var (camera, to, _) = shots[i];
            int every = Math.Max(to.Every, 1);
            // A camera's first turn comes early by its id, so cameras made together take turns rather than all drawing at once.
            long frame = _last.ContainsKey(to.Picture.Texture) ? _frame : _frame - (camera.Id % every);
            _last[to.Picture.Texture] = (frame, to.Asks);
        }

        return due;
    }

    private bool Due(in DrawsTo to)
    {
        if (!_last.TryGetValue(to.Picture.Texture, out var last) || to.Asks != last.Asks)
        {
            return true;
        }

        return !to.OnDemand && _frame - last.Frame >= Math.Max(to.Every, 1);
    }

    private long Waited(in DrawsTo to) =>
        _last.TryGetValue(to.Picture.Texture, out var last) ? _frame - last.Frame : long.MaxValue;

    // An insertion sort: there are few cameras, and it allocates nothing.
    private void LongestWaitingFirst(Span<(Entity Camera, DrawsTo To, Camera Shot)> shots)
    {
        for (int i = 1; i < shots.Length; i++)
        {
            var shot = shots[i];
            long waited = Waited(shot.To);
            int j = i - 1;
            while (j >= 0 && Waited(shots[j].To) < waited)
            {
                shots[j + 1] = shots[j];
                j--;
            }

            shots[j + 1] = shot;
        }
    }

    // Lets go of the pictures that were unloaded, once more are remembered than there are cameras.
    private void Forget(int cameras, Content content)
    {
        if (_last.Count <= cameras)
        {
            return;
        }

        foreach (var picture in _last.Keys)
        {
            if (content.Store.Slots.IsGone(picture.Index, picture.Generation))
            {
                _last.Remove(picture);
            }
        }
    }
}

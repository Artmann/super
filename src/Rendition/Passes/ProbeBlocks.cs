using System.Numerics;

namespace Rendition;

/// <summary>
/// One group's waiting probes for <see cref="ProbeWaitList"/>, in blocks of 4 slots along each axis. The probes stand
/// in a grid whose slots may wrap, so where a probe is along an axis depends only on its slot along that axis. A
/// block's nearest possible distance is then the sum of the nearest along each axis, however the slots wrap.
/// </summary>
internal sealed class ProbeBlocks
{
    private const int Side = 4;
    private const int SlotsPerBlock = Side * Side * Side;

    private readonly Int3 _counts;
    private readonly Int3 _blocks;

    // Per block, a bit for each slot whose probe was never captured, and one for each whose probe is dirty.
    private readonly ulong[][] _waiting;

    // Per slot, its block times SlotsPerBlock, plus its bit.
    private readonly int[] _places;

    // Where the probes of each slot along an axis are, and what each block along it may have.
    private readonly Axis _x;
    private readonly Axis _y;
    private readonly Axis _z;

    /// <summary>A grid of <paramref name="counts"/> probes along each axis, slot x + countX * (y + countY * z), none waiting.</summary>
    public ProbeBlocks(Int3 counts)
    {
        _counts = counts;
        _blocks = new Int3((counts.X + Side - 1) / Side, (counts.Y + Side - 1) / Side, (counts.Z + Side - 1) / Side);
        (_x, _y, _z) = (new Axis(counts.X, _blocks.X), new Axis(counts.Y, _blocks.Y), new Axis(counts.Z, _blocks.Z));
        _waiting = [new ulong[Count], new ulong[Count]];
        _places = new int[Probes];
        for (int slot = 0; slot < _places.Length; slot++)
        {
            var (x, y, z) = Axes(slot);
            int block = x / Side + _blocks.X * (y / Side + _blocks.Y * (z / Side));
            _places[slot] = block * SlotsPerBlock + x % Side + Side * (y % Side + Side * (z % Side));
        }
    }

    public int Count => _blocks.X * _blocks.Y * _blocks.Z;

    public int Probes => _counts.X * _counts.Y * _counts.Z;

    /// <summary>The probe in a slot is at <paramref name="position"/>.</summary>
    public void Place(int slot, Vector3 position)
    {
        var (x, y, z) = Axes(slot);
        _x.Positions[x] = position.X;
        _y.Positions[y] = position.Y;
        _z.Positions[z] = position.Z;
    }

    /// <summary>The probe in a slot waits in <paramref name="tier"/>, whatever it did before.</summary>
    public void Enlist(int slot, byte tier)
    {
        Delist(slot);
        int place = _places[slot];
        _waiting[tier][place / SlotsPerBlock] |= 1ul << (place % SlotsPerBlock);
    }

    /// <summary>The probe in a slot no longer waits.</summary>
    public void Delist(int slot)
    {
        int place = _places[slot];
        ulong others = ~(1ul << (place % SlotsPerBlock));
        _waiting[ProbeStates.NeverCaptured][place / SlotsPerBlock] &= others;
        _waiting[ProbeStates.Dirty][place / SlotsPerBlock] &= others;
    }

    /// <summary>Finds how near each block may be to the camera, and how far in front of it.</summary>
    public void Measure(Vector3 camera, Vector3 forward)
    {
        _x.Measure(camera.X, forward.X);
        _y.Measure(camera.Y, forward.Y);
        _z.Measure(camera.Z, forward.Z);
    }

    /// <summary>See <see cref="ProbeWaitList.Bounds"/>.</summary>
    public int Bounds(byte tier, int group, Span<ulong> into)
    {
        ulong[] waiting = _waiting[tier];
        int count = 0;
        int block = 0;
        for (int z = 0; z < _blocks.Z; z++)
        {
            for (int y = 0; y < _blocks.Y; y++)
            {
                float near = _y.Nearest[y] + _z.Nearest[z];
                float ahead = _y.Ahead[y] + _z.Ahead[z];
                for (int x = 0; x < _blocks.X; x++, block++)
                {
                    if (waiting[block] != 0)
                    {
                        float rank = ProbeCandidate.LowestRank(_x.Nearest[x] + near, _x.Ahead[x] + ahead, group);
                        into[count++] = ProbeKeys.Of(tier, rank, group, block);
                    }
                }
            }
        }

        return count;
    }

    /// <summary>See <see cref="ProbeWaitList.Number"/>.</summary>
    public int Number(byte tier, int group, int block, (Vector3 Position, Vector3 Forward) camera, Span<ulong> into)
    {
        int startX = block % _blocks.X * Side;
        int startY = block / _blocks.X % _blocks.Y * Side;
        int startZ = block / (_blocks.X * _blocks.Y) * Side;
        int count = 0;
        for (ulong left = _waiting[tier][block]; left != 0; left &= left - 1)
        {
            int bit = BitOperations.TrailingZeroCount(left);
            int x = startX + bit % Side;
            int y = startY + bit / Side % Side;
            int z = startZ + bit / (Side * Side);
            float rank = ProbeCandidate.Rank(new Vector3(_x.Positions[x], _y.Positions[y], _z.Positions[z]), group, camera.Position, camera.Forward);
            into[count++] = ProbeKeys.Of(tier, rank, group, x + _counts.X * (y + _counts.Y * z));
        }

        return count;
    }

    private (int X, int Y, int Z) Axes(int slot) =>
        (slot % _counts.X, slot / _counts.X % _counts.Y, slot / (_counts.X * _counts.Y));

    // One axis of the grid.
    private readonly struct Axis(int slots, int blocks)
    {
        // Per slot along the axis, where its probes are.
        public readonly float[] Positions = new float[slots];

        // Per block along the axis, the least its probes' offset from the camera adds to their squared distance, and the
        // most it adds to how far in front of the camera they are.
        public readonly float[] Nearest = new float[blocks];
        public readonly float[] Ahead = new float[blocks];

        public void Measure(float camera, float forward)
        {
            Array.Fill(Nearest, float.PositiveInfinity);
            Array.Fill(Ahead, float.NegativeInfinity);
            for (int i = 0; i < Positions.Length; i++)
            {
                float offset = Positions[i] - camera;
                Nearest[i / Side] = Math.Min(Nearest[i / Side], offset * offset);
                Ahead[i / Side] = Math.Max(Ahead[i / Side], offset * forward);
            }
        }
    }
}

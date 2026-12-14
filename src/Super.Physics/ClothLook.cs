namespace Super.Physics;

/// <summary>
/// Draws an entity's <see cref="Cloth"/> with <see cref="Surface"/>, on both sides, where the cloth is as the frame
/// blends between ticks. Its texture runs across the sheet from the top left corner at (0, 0) to the bottom right at
/// (1, 1), and shows mirrored on the back, as a printed banner does. A sheet without one isn't drawn, so the game can
/// draw its points itself. Needs the game's <see cref="Graphics"/>, so it draws in a game made with
/// <c>AddSuperPhysics</c>.
/// </summary>
public readonly record struct ClothLook(Surface Surface);

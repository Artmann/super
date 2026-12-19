using System.Numerics;
using Rendition;

namespace Super.Tests;

public class ModelsTests
{
    private const float Tolerance = 0.0001f;

    private readonly World _world = new();
    private readonly View _view = new();

    private Entity Spawn(Transform transform) => _world.Spawn(transform, new Model(ModelRef.Cube));

    private ReadOnlySpan<ModelDraw> Draw(float blend)
    {
        _view.Begin(blend);
        WorldFrame.Describe(_view, _world);
        return _view.Drawn;
    }

    [Fact]
    public void Draws_each_entity_with_a_transform_and_model_keyed_by_its_id()
    {
        var first = Spawn(Transform.At(new Vector3(1f, 0f, 0f)));
        var second = Spawn(Transform.At(new Vector3(2f, 0f, 0f)));
        _world.Add(second, new Model(ModelRef.Cube, new Vector3(1f, 0f, 0f)));
        _world.Add(_world.Create(), Transform.Identity); // No model, so it isn't drawn.

        var drawn = Draw(0f);

        Assert.Equal(2, drawn.Length);
        Assert.Equal(first.Id, drawn[0].Key);
        Assert.Equal(1f, drawn[0].Transform.Translation.X);
        Assert.Null(drawn[0].Color);
        Assert.Equal(second.Id, drawn[1].Key);
        Assert.Equal(new Vector3(1f, 0f, 0f), drawn[1].Color);
    }

    [Fact]
    public void A_models_mesh_mask_goes_with_its_draw_swimming_or_not()
    {
        var hero = new ModelRef(4);
        var mask = new MeshMask(4, 2, [1]);
        var still = _world.Create();
        _world.Add(still, Transform.Identity);
        _world.Add(still, new Model(hero, Meshes: mask));
        var swimming = _world.Create();
        _world.Add(swimming, Transform.Identity);
        _world.Add(swimming, new Model(hero, Meshes: mask));
        _world.Add(swimming, new Swim(0.1f, 1f, 0f));

        var drawn = Draw(0f).ToArray();

        Assert.Equal(2, drawn.Length);
        Assert.All(drawn, draw => Assert.Same(mask, draw.Meshes));
    }

    [Fact]
    public void A_models_opacity_goes_with_its_draw()
    {
        var entity = Spawn(Transform.Identity);
        _world.Add(entity, new Model(ModelRef.Cube, Opacity: 0.4f));

        Assert.Equal(0.4f, Assert.Single(Draw(0f).ToArray()).Opacity);
    }

    [Fact]
    public void A_models_texture_goes_with_its_draw()
    {
        var entity = Spawn(Transform.Identity);
        _world.Add(entity, new Model(ModelRef.Cube, Texture: new TextureRef(3)));

        Assert.Equal(new TextureRef(3), Assert.Single(Draw(0f).ToArray()).Texture);
    }

    [Fact]
    public void A_models_layers_and_marks_go_with_its_draw()
    {
        var plain = Spawn(Transform.Identity);
        var marked = Spawn(Transform.At(new Vector3(1f, 0f, 0f)));
        _world.Add(marked, new Layers(0b100));
        _world.Add(marked, new AlwaysDrawn());
        _world.Add(marked, new StudioSubject());

        var drawn = Draw(0f).ToArray();

        Assert.Equal(2, drawn.Length);
        var first = drawn.Single(draw => draw.Key == plain.Id);
        var second = drawn.Single(draw => draw.Key == marked.Id);
        Assert.Equal(0u, first.Layers.Mask);
        Assert.Equal(DrawMarks.None, first.Marks);
        Assert.Equal(0b100u, second.Layers.Mask);
        Assert.Equal(DrawMarks.AlwaysDrawn | DrawMarks.PicturesOnly, second.Marks);
    }

    [Fact]
    public void A_world_with_no_transforms_draws_nothing()
    {
        _world.Create();

        Assert.Equal(0, Draw(0f).Length);
    }

    [Fact]
    public void A_new_entity_starts_where_it_is()
    {
        Spawn(Transform.At(new Vector3(4f, 0f, 0f)));

        Assert.Equal(4f, Draw(0.5f)[0].Transform.Translation.X, Tolerance);
    }

    [Fact]
    public void An_entity_blends_from_where_it_was_before_the_tick()
    {
        var entity = Spawn(Transform.At(Vector3.Zero));

        LastTicks.Remember(_world);
        _world.Get<Transform>(entity).Position = new Vector3(4f, 0f, 0f);

        Assert.Equal(1f, Draw(0.25f)[0].Transform.Translation.X, Tolerance);
        Assert.Equal(4f, Draw(1f)[0].Transform.Translation.X, Tolerance);
    }

    [Fact]
    public void A_static_entity_does_not_blend()
    {
        var entity = Spawn(Transform.At(Vector3.Zero));

        LastTicks.Remember(_world);
        _world.Add(entity, new Static()); // Made static after it was remembered.
        _world.Get<Transform>(entity).Position = new Vector3(4f, 0f, 0f);

        Assert.Equal(4f, Draw(0.25f)[0].Transform.Translation.X, Tolerance);
    }

    [Fact]
    public void A_child_follows_its_parent()
    {
        var parent = Spawn(Transform.At(new Vector3(10f, 0f, 0f)));
        var child = Spawn(Transform.At(new Vector3(0f, 1f, 0f)));
        _world.Add(child, new Parent(parent));

        var drawn = Draw(0f);

        var childDraw = drawn[0].Key == child.Id ? drawn[0] : drawn[1];
        Assert.Equal(new Vector3(10f, 1f, 0f), childDraw.Transform.Translation);
    }

    [Fact]
    public void A_child_turns_and_grows_with_its_parent()
    {
        var parent = Spawn(new Transform(Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f), new Vector3(2f)));
        var child = Spawn(Transform.At(new Vector3(0f, 0f, 1f)));
        _world.Add(child, new Parent(parent));

        var drawn = Draw(0f);

        var childDraw = drawn[0].Key == child.Id ? drawn[0] : drawn[1];
        var at = childDraw.Transform.Translation;
        Assert.Equal(2f, at.X, Tolerance);
        Assert.Equal(0f, at.Y, Tolerance);
        Assert.Equal(0f, at.Z, Tolerance);
    }

    [Fact]
    public void A_child_follows_its_parent_between_ticks()
    {
        var parent = Spawn(Transform.At(Vector3.Zero));
        var child = Spawn(Transform.Identity);
        _world.Add(child, new Parent(parent));

        LastTicks.Remember(_world);
        _world.Get<Transform>(parent).Position = new Vector3(4f, 0f, 0f);

        var drawn = Draw(0.5f);
        var childDraw = drawn[0].Key == child.Id ? drawn[0] : drawn[1];
        Assert.Equal(2f, childDraw.Transform.Translation.X, Tolerance);
    }

    [Fact]
    public void A_child_given_a_dead_parent_draws_where_it_is()
    {
        var parent = Spawn(Transform.At(new Vector3(10f, 0f, 0f)));
        _world.Destroy(parent);
        var child = Spawn(Transform.At(new Vector3(0f, 1f, 0f)));
        _world.Add(child, new Parent(parent));

        var drawn = Draw(0f);

        Assert.Equal(new Vector3(0f, 1f, 0f), Assert.Single(drawn.ToArray()).Transform.Translation);
    }

    [Fact]
    public void A_swimming_entity_passes_its_motion_and_blends_its_phase()
    {
        var entity = Spawn(Transform.Identity);
        _world.Add(entity, new Swim(0.1f, 1f, 0f));

        LastTicks.Remember(_world);
        _world.Get<Swim>(entity).Phase = 2f;

        Assert.Equal(new SwimMotion(0.1f, 1f, 1f), Draw(0.5f)[0].Swim);
    }

    [Fact]
    public void An_animated_entity_passes_its_pose()
    {
        var joint = JointPose.Identity;
        var rig = new Rig(
            new Skeleton(["root"], [-1], [joint], [Matrix4x4.Identity], Matrix4x4.Identity),
            [new AnimationClip("still", 1f, 1, [joint, joint])]);
        var animator = new AnimationController<Stance, Stance>(rig).State(Stance.Still, rig.Clip("still")).Start(Stance.Still);
        var animated = Spawn(Transform.Identity);
        _world.Add(animated, new Animated(animator));
        Spawn(Transform.Identity);

        var drawn = Draw(0f).ToArray();

        Assert.Same(animator.Pose, drawn.Single(draw => draw.Key == animated.Id).Pose);
        Assert.Null(drawn.Single(draw => draw.Key != animated.Id).Pose);
    }

    [Fact]
    public void An_animated_entity_notes_where_it_was_drawn_for_its_clip_sounds()
    {
        var rig = StillRig();
        var animator = new AnimationController<Stance, Stance>(rig).State(Stance.Still, rig.Clip("still")).Start(Stance.Still);
        var parent = _world.Create();
        _world.Add(parent, Transform.At(new Vector3(0f, 0f, -5f)));
        var entity = Spawn(Transform.At(new Vector3(3f, 0f, 0f)));
        _world.Add(entity, new Parent(parent));
        _world.Add(entity, new Animated(animator));
        Assert.Null(animator.Pose.Drawn);

        Draw(0f);

        Assert.Equal(new Vector3(3f, 0f, -5f), animator.Pose.Drawn?.Translation);
    }

    [Fact]
    public void An_animated_entity_without_a_model_draws_its_rigs_model()
    {
        var rig = StillRig();
        rig.Model = new ModelRef(7);
        var animator = new AnimationController<Stance, Stance>(rig).State(Stance.Still, rig.Clip("still")).Start(Stance.Still);
        var entity = _world.Create();
        _world.Add(entity, Transform.Identity);
        _world.Add(entity, new Animated(animator));

        var draw = Assert.Single(Draw(0f).ToArray());

        Assert.Equal(new ModelRef(7), draw.Model);
        Assert.Same(animator.Pose, draw.Pose);
    }

    [Fact]
    public void An_animated_entity_with_no_model_anywhere_is_explained()
    {
        var rig = StillRig();
        var animator = new AnimationController<Stance, Stance>(rig).State(Stance.Still, rig.Clip("still")).Start(Stance.Still);
        var entity = _world.Create();
        _world.Add(entity, Transform.Identity);
        _world.Add(entity, new Animated(animator));

        var problem = Assert.Throws<InvalidOperationException>(() => Draw(0f));

        Assert.Equal(
            $"Entity {entity.Id} is Animated with no Model, and its animator's rig wasn't read with content.Rig, so there's no model to draw. Add a Model.",
            problem.Message);
    }

    private static Rig StillRig()
    {
        var joint = JointPose.Identity;
        return new Rig(
            new Skeleton(["root"], [-1], [joint], [Matrix4x4.Identity], Matrix4x4.Identity),
            [new AnimationClip("still", 1f, 1, [joint, joint])]);
    }

    private enum Stance
    {
        Still,
    }

    [Fact]
    public void Static_entities_draw_static()
    {
        var still = Spawn(Transform.At(new Vector3(1f, 0f, 0f)));
        _world.Add(still, new Static());
        Spawn(Transform.At(new Vector3(2f, 0f, 0f)));

        var drawn = Draw(0f).ToArray();

        Assert.Equal(2, drawn.Length);
        Assert.True(drawn.Single(draw => draw.Key == still.Id).Static);
        Assert.False(drawn.Single(draw => draw.Key != still.Id).Static);
    }

    [Fact]
    public void Static_entity_that_swims_is_explained()
    {
        var fish = Spawn(Transform.Identity);
        _world.Add(fish, new Static());
        _world.Add(fish, new Swim(0.1f, 1f, 0f));

        var error = Assert.Throws<ArgumentException>(() => { Draw(0f); });

        Assert.Contains($"Model {fish.Id} is static", error.Message);
        Assert.Contains("swim", error.Message);
    }

    [Fact]
    public void Keys_stay_stable_as_entities_come_and_go()
    {
        var first = Spawn(Transform.Identity);
        var second = Spawn(Transform.Identity);
        _world.Destroy(first);

        var drawn = Draw(0f);

        Assert.Equal(second.Id, Assert.Single(drawn.ToArray()).Key);
    }
}

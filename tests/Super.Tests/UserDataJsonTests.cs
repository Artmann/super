using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Super.Tests;

/// <summary>UseJson sets how the whole program reads user data, so nothing else runs beside these.</summary>
[CollectionDefinition(nameof(UserDataJsonTests), DisableParallelization = true)]
public sealed class UserDataJsonCollection;

[Collection(nameof(UserDataJsonTests))]
[Trait("Speed", "Slow")]
public sealed partial class UserDataJsonTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "user-data-json-tests-" + Guid.NewGuid().ToString("N"));

    public class Known
    {
        public bool SeenIntro;
        public int Chapters { get; set; } = 1;
    }

    public class Unknown
    {
        public int Level;
    }

    [JsonSourceGenerationOptions(IncludeFields = true)]
    [JsonSerializable(typeof(Known))]
    private sealed partial class KnownJson : JsonSerializerContext;

    /// <summary>Passes on what the generated code gives, and keeps which classes it had.</summary>
    private sealed class Listening(IJsonTypeInfoResolver inner) : IJsonTypeInfoResolver
    {
        public HashSet<Type> Given { get; } = [];

        public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options)
        {
            JsonTypeInfo? info = inner.GetTypeInfo(type, options);
            if (info is not null)
            {
                Given.Add(type);
            }

            return info;
        }
    }

    public void Dispose()
    {
        UserData.UseJson(new DefaultJsonTypeInfoResolver());
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void A_class_with_generated_code_uses_it_and_keeps_its_fields_and_properties()
    {
        var resolver = new Listening(KnownJson.Default);
        UserData.UseJson(resolver);

        var data = new UserData(_folder);
        data.Get<Known>().SeenIntro = true;
        data.Get<Known>().Chapters = 4;
        data.Save<Known>();
        var read = new UserData(_folder).Get<Known>();

        Assert.Contains(typeof(Known), resolver.Given);
        Assert.True(read.SeenIntro);
        Assert.Equal(4, read.Chapters);
    }

    [Fact]
    public void A_class_without_generated_code_is_still_kept()
    {
        UserData.UseJson(KnownJson.Default);

        var data = new UserData(_folder);
        data.Get<Unknown>().Level = 3;
        data.Save<Unknown>();

        Assert.Equal(3, new UserData(_folder).Get<Unknown>().Level);
    }

    [Fact]
    public void The_file_is_the_same_with_and_without_generated_code()
    {
        string path = Path.Combine(_folder, "Known.json");
        new UserData(_folder).Save<Known>();
        string reflected = File.ReadAllText(path);

        UserData.UseJson(KnownJson.Default);
        new UserData(_folder).Save<Known>();

        Assert.Contains("\"SeenIntro\": false", reflected);
        Assert.Equal(reflected, File.ReadAllText(path));
    }

    [Fact]
    public void It_can_be_set_again_after_user_data_was_used()
    {
        UserData.UseJson(KnownJson.Default);
        new UserData(_folder).Save<Known>();
        var second = new Listening(KnownJson.Default);

        UserData.UseJson(second);
        new UserData(_folder).Get<Known>();

        Assert.Contains(typeof(Known), second.Given);
    }
}

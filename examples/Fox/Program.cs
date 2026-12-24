using Fox;
using Super;

var options = new GameOptions { Title = "Fox", Width = 1600, Height = 900 };
switch (Environment.GetEnvironmentVariable("FOX_IK"))
{
    case "lean" or "tail":
        Game.Run<RunningFox>(options);
        break;
    case "spider":
        Game.Run<Spider>(options);
        break;
    case "tentacle":
        Game.Run<Tentacle>(options);
        break;
    case "steps" or "steps-off" or "slope" or "slope-off":
        Game.Run<Footing>(options);
        break;
    default:
        Game.Run<FoxGame>(options);
        break;
}

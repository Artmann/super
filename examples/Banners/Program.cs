using BannersExample;
using Super;
using Super.Physics;

Game.Run<BannersGame>(
    new GameOptions { Title = "Banners", Id = "banners", Width = 1280, Height = 720 },
    services => services.AddSuperPhysics());

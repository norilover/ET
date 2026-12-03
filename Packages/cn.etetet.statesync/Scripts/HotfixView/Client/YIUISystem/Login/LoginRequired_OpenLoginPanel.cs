namespace ET.Client
{
    [Event(SceneType.Client)]
    public class LoginRequired_OpenLoginPanel : AEvent<Scene, LoginRequired>
    {
        protected override async ETTask Run(Scene root, LoginRequired args)
        {
            await root.YIUIRoot().OpenPanelAsync<LoginPanelComponent>();
        }
    }
}

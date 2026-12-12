using Microsoft.Xna.Framework;

namespace Nine.Screens;

public interface IScreen : IDisposable
{
    /// <summary>
    /// 当该画面被设置为活动画面时调用
    /// </summary>
    void OnActivated();

    /// <summary>
    /// 当该画面被取消设置为活动画面时调用
    /// </summary>
    void OnDeactivated();

    /// <summary>
    /// 当窗口失去焦点时调用
    /// </summary>
    void OnWindowLostFocus();

    /// <summary>
    /// 当窗口获得焦点时调用
    /// </summary>
    void OnWindowGotFocus();

    void Update(GameTime gameTime);

    void Draw(GameTime gameTime);
}

public interface IVisualConfigurableScreen<TVisualState>
    : IScreen,
        IVisualConfigurable<TVisualState>;

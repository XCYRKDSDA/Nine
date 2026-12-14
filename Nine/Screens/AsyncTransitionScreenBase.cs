using Microsoft.Xna.Framework;

namespace Nine.Screens;

/// <summary>
/// 异步过渡界面基类
/// </summary>
public abstract class AsyncTransitionScreenBase(
    IScreen prevScreen,
    ITaskLike<IScreen> nextScreenTask
) : IRetargetableTransitionScreen
{
    private IScreen? _retargetedNextScreen;

    public IScreen PrevScreen => prevScreen;

    public IScreen? NextScreen =>
        _retargetedNextScreen
        ?? (nextScreenTask.IsCompletedSuccessfully ? nextScreenTask.Result : null);

    public TransitionState TransitionState { get; protected set; } = TransitionState.Pending;

    public virtual void ValidateTarget(Type targetScreenType)
    {
        var requiredTargetType = typeof(IScreen);
        if (!requiredTargetType.IsAssignableFrom(targetScreenType))
            throw new ArgumentException(
                $"过渡屏幕 {GetType()} 要求目标类型为 {requiredTargetType}, "
                    + $"实际目标类型为 {targetScreenType}.",
                nameof(targetScreenType)
            );
    }

    public virtual void Retarget(IScreen nextScreen) => _retargetedNextScreen = nextScreen;

    public virtual void OnActivated() { }

    public virtual void OnDeactivated() { }

    public virtual void OnWindowLostFocus() { }

    public virtual void OnWindowGotFocus() { }

    public virtual void Update(GameTime gameTime)
    {
        // 前后界面各自照常更新
        prevScreen.Update(gameTime);
        NextScreen?.Update(gameTime);
    }

    public virtual void UpdateBackward(GameTime gameTime)
    {
        // 前后界面各自照常更新
        prevScreen.Update(gameTime);
        NextScreen?.Update(gameTime);
    }

    public abstract void Draw(GameTime gameTime);

    public virtual void Dispose() { }
}

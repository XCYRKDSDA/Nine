using Microsoft.Xna.Framework;

namespace Nine.Screens;

/// <summary>
/// 过渡界面基类
/// </summary>
/// <typeparam name="TSourceState">源界面的过渡视觉状态类型</typeparam>
/// <typeparam name="TTargetState">目标界面的过渡视觉状态类型</typeparam>
public abstract class StatefulTransitionScreenBase<TSourceState, TTargetState>(
    IVisualConfigurableScreen<TSourceState> prevScreen,
    IVisualConfigurableScreen<TTargetState> nextScreen
) : TransitionScreenBase(prevScreen, nextScreen)
{
    public new IVisualConfigurableScreen<TSourceState> PrevScreen => prevScreen;

    public new IVisualConfigurableScreen<TTargetState> NextScreen =>
        (IVisualConfigurableScreen<TTargetState>)base.NextScreen;

    public override void ValidateTarget(Type targetScreenType)
    {
        var requiredTargetType = typeof(IVisualConfigurableScreen<TTargetState>);
        if (!requiredTargetType.IsAssignableFrom(targetScreenType))
            throw new ArgumentException(
                $"过渡屏幕 {GetType()} 要求目标类型为 {requiredTargetType}, "
                    + $"实际目标类型为 {targetScreenType}.",
                nameof(targetScreenType)
            );
    }

    protected abstract (TSourceState SourceState, TTargetState TargetState) UpdateVisualState(
        TSourceState? sourceDefaultState,
        TTargetState? targetDefaultState
    );

    public override void OnActivated()
    {
        base.OnActivated();
        prevScreen.EnterConfigurationMode();
        NextScreen.EnterConfigurationMode();
    }

    public override void OnDeactivated()
    {
        base.OnDeactivated();
        prevScreen.ExitConfigurationMode();
        NextScreen.ExitConfigurationMode();
    }

    public override void Draw(GameTime gameTime)
    {
        // 插值得到当前过渡状态
        var sourceDefaultState = prevScreen.GetDefaultVisualState();
        var targetDefaultState = NextScreen.GetDefaultVisualState();
        var (sourceState, targetState) = UpdateVisualState(sourceDefaultState, targetDefaultState);

        // 应用过渡状态, 控制前后界面的过渡效果
        prevScreen.ApplyVisualState(sourceState);
        NextScreen.ApplyVisualState(targetState);
    }
}

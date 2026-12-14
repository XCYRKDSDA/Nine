using Microsoft.Xna.Framework;

namespace Nine.Screens;

public enum TransitionState
{
    Pending,
    InProgress,
    Completed,
}

public interface ITransitionScreen : IScreen
{
    /// <summary>
    /// 反向更新, 使得过渡界面可以逆转
    /// </summary>
    void UpdateBackward(GameTime gameTime);

    TransitionState TransitionState { get; }
}

public interface IRetargetableTransitionScreen : ITransitionScreen
{
    /// <summary>
    /// 校验新的目标屏幕类型是否满足过渡的重绑定要求.
    /// </summary>
    /// <param name="targetScreenType">新的目标屏幕类型.</param>
    /// <remarks>
    /// 仅由 <see cref="ScreenManager"/> 在创建替换导航前调用.
    /// </remarks>
    void ValidateTarget(Type targetScreenType);

    /// <summary>
    /// 将已完成且非活跃的过渡绑定到新的目标屏幕.
    /// </summary>
    /// <param name="nextScreen">满足过渡重绑定要求的新目标屏幕.</param>
    /// <remarks>
    /// 仅由 <see cref="ScreenManager"/> 在完成导航校验后调用.
    /// </remarks>
    void Retarget(IScreen nextScreen);
}

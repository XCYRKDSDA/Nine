using System.Diagnostics;
using Microsoft.Xna.Framework;

namespace Nine.Screens;

public enum ExistingTransitionPolicy
{
    // 替换完成后销毁栈中保存的返回过渡.
    Dispose,

    // 替换完成后保留返回过渡, 并将其目标屏幕改为新屏幕.
    Preserve,
}

internal enum NavigationDirection
{
    Push,
    Pop,

    // 替换当前屏幕, 保留下层屏幕栈.
    Replace,
}

internal enum FocusEvent
{
    LostFocus,
    GotFocus,
}

internal enum TransitionDirection
{
    Forward,
    Backward,
}

internal interface INavigation
{
    NavigationDirection NavigationDirection { get; }

    // 替换导航的返回过渡处置策略; 非替换导航为空.
    ExistingTransitionPolicy? ExistingTransitionPolicy { get; }
}

internal interface INavigationWithTransition : INavigation
{
    TransitionDirection TransitionDirection { get; }

    ITransitionScreen TransitionScreen { get; }
}

internal record NavigationWithoutTransition(
    NavigationDirection NavigationDirection,
    IScreen? PrevScreen,
    IScreen NextScreen,
    IReadOnlyDictionary<string, object>? Query,
    ExistingTransitionPolicy? ExistingTransitionPolicy = null
) : INavigation;

internal record NavigationWithTransition(
    NavigationDirection NavigationDirection,
    IScreen PrevScreen,
    ITransitionScreen TransitionScreen,
    IScreen NextScreen,
    TransitionDirection TransitionDirection,
    IReadOnlyDictionary<string, object>? Query,
    ExistingTransitionPolicy? ExistingTransitionPolicy = null
) : INavigationWithTransition;

internal record NavigationWithAsynchronousTransition(
    NavigationDirection NavigationDirection,
    IScreen PrevScreen,
    ITransitionScreen TransitionScreen,
    ITaskLike<IScreen> NextScreenTask,
    TransitionDirection TransitionDirection,
    IReadOnlyDictionary<string, object>? Query,
    ExistingTransitionPolicy? ExistingTransitionPolicy = null
) : INavigationWithTransition;

internal record StackedScreen(IScreen Screen, ITransitionScreen? Departure);

public sealed class ScreenManager(IScreenFactory screenFactory, Game game)
    : DrawableGameComponent(game)
{
    // 界面栈. 存储不活跃的那些界面
    private readonly Stack<StackedScreen> _screenStack = [];

    private INavigation? _navigationRequest = null;

    private object? _activeStatus = null;

    // 导航期间不通知过渡屏幕, 只保留最后发生的焦点事件, 导航完成后交付给目标屏幕.
    private FocusEvent? _pendingFocusEvent = null;

    public bool Transitioning => _activeStatus is INavigation;

    public override void Initialize()
    {
        base.Initialize();
        Game.Deactivated += OnGameDeactivated;
        Game.Activated += OnGameActivated;
    }

    private static void NotifyFocusEvent(IScreen screen, FocusEvent focusEvent)
    {
        switch (focusEvent)
        {
            case FocusEvent.LostFocus:
                screen.OnWindowLostFocus();
                break;
            case FocusEvent.GotFocus:
                screen.OnWindowGotFocus();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(focusEvent));
        }
    }

    private void UpdateWindowFocus(FocusEvent focusEvent)
    {
        if (_activeStatus is IScreen activeScreen && _navigationRequest is null)
        {
            _pendingFocusEvent = null;
            NotifyFocusEvent(activeScreen, focusEvent);
        }
        else
            _pendingFocusEvent = focusEvent;
    }

    private void OnGameDeactivated(object? sender, EventArgs e)
    {
        UpdateWindowFocus(FocusEvent.LostFocus);
    }

    private void OnGameActivated(object? sender, EventArgs e)
    {
        UpdateWindowFocus(FocusEvent.GotFocus);
    }

    /// <summary>
    /// 在创建替换导航前, 校验保留策略与栈顶返回过渡是否接受新的目标屏幕类型.
    /// </summary>
    private void ValidateExistingTransition(
        Type targetScreenType,
        ExistingTransitionPolicy existingTransitionPolicy
    )
    {
        if (
            existingTransitionPolicy != ExistingTransitionPolicy.Dispose
            && existingTransitionPolicy != ExistingTransitionPolicy.Preserve
        )
            throw new ArgumentOutOfRangeException(nameof(existingTransitionPolicy));

        // Dispose 策略会清除返回过渡, 空栈没有返回过渡.
        if (existingTransitionPolicy == ExistingTransitionPolicy.Dispose || _screenStack.Count == 0)
            return;

        // 栈顶 Departure 是进入当前屏幕时保存的返回过渡.
        if (_screenStack.Peek().Departure is not { } departure)
            return;

        if (departure is not IRetargetableTransitionScreen retargetable)
            throw new NotSupportedException($"返回过渡 {departure.GetType()} 不支持保留.");

        if (retargetable.TransitionState != TransitionState.Completed)
            throw new InvalidOperationException($"返回过渡 {departure.GetType()} 尚未完成, 无法保留.");

        // 保留返回过渡时, 由过渡自身校验新的目标屏幕类型.
        retargetable.ValidateTarget(targetScreenType);
    }

    /// <summary>
    /// 创建同步导航请求; 替换导航在创建目标屏幕前校验返回过渡.
    /// </summary>
    private void RequestNavigation(
        NavigationDirection navigationDirection,
        Type targetScreenType,
        object? context,
        Type? transitionScreenType,
        object? transitionArguments,
        IReadOnlyDictionary<string, object>? query,
        ExistingTransitionPolicy? existingTransitionPolicy
    )
    {
        Debug.Assert(targetScreenType.IsAssignableTo(typeof(IScreen)));

        if (_navigationRequest is INavigation)
            throw new InvalidOperationException("当前正在发生导航, 禁止再次发生导航!");

        // 获取当前界面
        var currentScreen = _activeStatus as IScreen;

        if (navigationDirection == NavigationDirection.Replace)
        {
            if (currentScreen is null)
                throw new InvalidOperationException("当前屏幕为空, 无法替换屏幕!");

            // 替换请求创建前确认保留策略与新的目标屏幕类型兼容.
            ValidateExistingTransition(targetScreenType, existingTransitionPolicy!.Value);
        }

        // 创建下一个界面
        var targetScreen = screenFactory.CreateScreen(targetScreenType, context);

        if (transitionScreenType is null)
        {
            // 若无须过渡, 则直接切换到下一个界面
            _navigationRequest = new NavigationWithoutTransition(
                navigationDirection,
                currentScreen,
                targetScreen,
                query,
                existingTransitionPolicy
            );
        }
        else
        {
            // 若指定了过渡, 则创建并切换到过渡界面
            Debug.Assert(transitionScreenType.IsAssignableTo(typeof(ITransitionScreen)));
            if (currentScreen is null)
                throw new InvalidOperationException("当前屏幕为空, 无法创建过渡!");
            var transitionScreen = screenFactory.CreateTransitionScreen(
                transitionScreenType,
                currentScreen,
                targetScreen,
                transitionArguments
            );
            _navigationRequest = new NavigationWithTransition(
                navigationDirection,
                currentScreen,
                transitionScreen,
                targetScreen,
                TransitionDirection.Forward,
                query,
                existingTransitionPolicy
            );
        }
    }

    public void Forward(
        Type targetScreenType,
        object? context = null,
        Type? transitionScreenType = null,
        object? transitionArguments = null,
        IReadOnlyDictionary<string, object>? query = null
    )
    {
        RequestNavigation(
            NavigationDirection.Push,
            targetScreenType,
            context,
            transitionScreenType,
            transitionArguments,
            query,
            null
        );
    }

    /// <summary>
    /// 用目标屏幕替换当前屏幕, 并指定栈中返回过渡的处置策略.
    /// </summary>
    public void Replace(
        Type targetScreenType,
        ExistingTransitionPolicy existingTransitionPolicy,
        object? context = null,
        Type? transitionScreenType = null,
        object? transitionArguments = null,
        IReadOnlyDictionary<string, object>? query = null
    )
    {
        RequestNavigation(
            NavigationDirection.Replace,
            targetScreenType,
            context,
            transitionScreenType,
            transitionArguments,
            query,
            existingTransitionPolicy
        );
    }

    // 创建异步导航请求; 替换导航在启动目标加载前校验返回过渡.
    private void RequestNavigation2(
        NavigationDirection navigationDirection,
        Type targetScreenType,
        Task<object?> contextTask,
        Type transitionScreenType,
        object? transitionArguments,
        IReadOnlyDictionary<string, object>? query,
        ExistingTransitionPolicy? existingTransitionPolicy
    )
    {
        Debug.Assert(targetScreenType.IsAssignableTo(typeof(IScreen)));

        if (_navigationRequest is INavigation)
            throw new InvalidOperationException("当前正在发生导航, 禁止再次发生导航!");

        // 获取当前界面
        var currentScreen = _activeStatus as IScreen;

        if (navigationDirection == NavigationDirection.Replace)
        {
            if (currentScreen is null)
                throw new InvalidOperationException("当前屏幕为空, 无法替换屏幕!");

            // 异步目标加载开始前确认保留策略与新的目标屏幕类型兼容.
            ValidateExistingTransition(targetScreenType, existingTransitionPolicy!.Value);
        }

        // 创建并切换到过渡界面
        Debug.Assert(transitionScreenType.IsAssignableTo(typeof(ITransitionScreen)));
        if (currentScreen is null)
            throw new InvalidOperationException("当前屏幕为空, 无法创建过渡!");

        // 创建下一个界面
        var targetScreenTask = screenFactory.CreateScreen2(targetScreenType, contextTask);
        var transitionScreen = screenFactory.CreateTransitionScreen2(
            transitionScreenType,
            currentScreen,
            targetScreenTask,
            transitionArguments
        );
        _navigationRequest = new NavigationWithAsynchronousTransition(
            navigationDirection,
            currentScreen,
            transitionScreen,
            targetScreenTask,
            TransitionDirection.Forward,
            query,
            existingTransitionPolicy
        );
    }

    public void Forward2(
        Type targetScreenType,
        Task<object?> contextTask,
        Type transitionScreenType,
        object? transitionArguments = null,
        IReadOnlyDictionary<string, object>? query = null
    )
    {
        RequestNavigation2(
            NavigationDirection.Push,
            targetScreenType,
            contextTask,
            transitionScreenType,
            transitionArguments,
            query,
            null
        );
    }

    /// <summary>
    /// 异步创建目标屏幕并替换当前屏幕, 同时指定返回过渡的处置策略.
    /// </summary>
    public void Replace2(
        Type targetScreenType,
        Task<object?> contextTask,
        Type transitionScreenType,
        ExistingTransitionPolicy existingTransitionPolicy,
        object? transitionArguments = null,
        IReadOnlyDictionary<string, object>? query = null
    )
    {
        RequestNavigation2(
            NavigationDirection.Replace,
            targetScreenType,
            contextTask,
            transitionScreenType,
            transitionArguments,
            query,
            existingTransitionPolicy
        );
    }

    public void Backward(
        Type? transitionScreenType = null,
        object? transitionArguments = null,
        IReadOnlyDictionary<string, object>? query = null
    )
    {
        // 获取当前界面
        var currentScreen = (IScreen)_activeStatus!;

        if (_navigationRequest is INavigation)
            throw new InvalidOperationException("当前正在发生导航, 禁止再次发生导航!");

        // 获取上一个界面
        if (_screenStack.Count == 0)
            throw new InvalidOperationException("当前界面栈中没有暂存的界面, 无法返回!");
        var (targetScreen, originalTransition) = _screenStack.Peek();

        if (transitionScreenType is null && originalTransition is null)
        {
            // 若无须过渡, 则直接切换到下一个界面
            _navigationRequest = new NavigationWithoutTransition(
                NavigationDirection.Pop,
                currentScreen,
                targetScreen,
                query
            );
        }
        else
        {
            ITransitionScreen transitionScreen;
            TransitionDirection transitionDirection;
            if (transitionScreenType is not null)
            {
                // 若显示指定了过渡, 则创建并切换到过渡界面
                Debug.Assert(transitionScreenType.IsAssignableTo(typeof(ITransitionScreen)));
                transitionScreen = screenFactory.CreateTransitionScreen(
                    transitionScreenType,
                    currentScreen,
                    targetScreen,
                    transitionArguments
                );
                transitionDirection = TransitionDirection.Forward;
            }
            else
            {
                // 否则直接复用原本的过渡
                transitionScreen = originalTransition!;
                transitionDirection = TransitionDirection.Backward;
            }
            _navigationRequest = new NavigationWithTransition(
                NavigationDirection.Pop,
                currentScreen,
                transitionScreen,
                targetScreen,
                transitionDirection,
                query
            );
        }
    }

    private void StartNavigation()
    {
        Debug.Assert(_navigationRequest is not null);

        // 导航可能从失焦状态开始, 此时没有新的焦点事件, 补充一次失焦通知.
        if (_pendingFocusEvent is null && !Game.IsActive)
            _pendingFocusEvent = FocusEvent.LostFocus;

        IScreen? prevScreen;
        IScreen? nextScreen = null;
        ITransitionScreen? transitionScreen = null;
        IReadOnlyDictionary<string, object>? query = null;

        if (_navigationRequest is NavigationWithoutTransition navigation1)
            (_, prevScreen, nextScreen, query, _) = navigation1;
        else if (_navigationRequest is NavigationWithTransition navigation2)
            (_, prevScreen, transitionScreen, nextScreen, _, query, _) = navigation2;
        else if (_navigationRequest is NavigationWithAsynchronousTransition navigation3)
            (_, prevScreen, transitionScreen, _, _, query, _) = navigation3;
        else
            throw new NotImplementedException();

        prevScreen?.OnDeactivated();
        transitionScreen?.OnActivated();

        // 过渡开始时直接交付给目标界面; 异步目标尚未创建, 加载完成后交付
        if (query is not null && nextScreen is IQueryAttributable attributable)
            attributable.ApplyQueryAttributes(query);

        _activeStatus = _navigationRequest;
        _navigationRequest = null;
    }

    private static TransitionState GetTargetTransitionState(TransitionDirection transitionDirection)
    {
        return transitionDirection switch
        {
            TransitionDirection.Forward => TransitionState.Completed,
            TransitionDirection.Backward => TransitionState.Pending,
            _ => throw new NotImplementedException(),
        };
    }

    private bool CheckNavigationDone()
    {
        return _activeStatus switch
        {
            null or IScreen => false,
            NavigationWithoutTransition nav1 => true,
            NavigationWithTransition nav2 => nav2.TransitionScreen.TransitionState
                == GetTargetTransitionState(nav2.TransitionDirection),
            NavigationWithAsynchronousTransition nav3 => nav3.TransitionScreen.TransitionState
                == GetTargetTransitionState(nav3.TransitionDirection)
                && nav3.NextScreenTask.IsCompleted,
            _ => throw new NotImplementedException(),
        };
    }

    private void FinalizeNavigation()
    {
        Debug.Assert(_activeStatus is INavigation);

        NavigationDirection dir;
        IScreen? prevScreen;
        ITransitionScreen? transitionScreen = null;
        IScreen nextScreen;
        TransitionDirection transDir;

        if (_activeStatus is NavigationWithoutTransition navigation1)
        {
            // 当导航无须过渡时, 总是执行导航
            (dir, prevScreen, nextScreen, _, _) = navigation1;
            transDir = TransitionDirection.Forward;
        }
        else if (_activeStatus is NavigationWithTransition navigation2)
        {
            (dir, prevScreen, transitionScreen, nextScreen, transDir, _, _) = navigation2;
            Debug.Assert(transitionScreen.TransitionState == GetTargetTransitionState(transDir));
        }
        else if (_activeStatus is NavigationWithAsynchronousTransition navigation3)
        {
            ITaskLike<IScreen> nextScreenTask;
            (dir, prevScreen, transitionScreen, nextScreenTask, transDir, _, _) = navigation3;
            Debug.Assert(transitionScreen.TransitionState == GetTargetTransitionState(transDir));
            Debug.Assert(nextScreenTask.IsCompleted);
            nextScreen = nextScreenTask.Result;
        }
        else
            throw new NotImplementedException();

        transitionScreen?.OnDeactivated();
        if (prevScreen is not null)
        {
            if (dir is NavigationDirection.Push)
                _screenStack.Push(new(prevScreen, transitionScreen));
            else if (dir is NavigationDirection.Pop)
            {
                prevScreen.Dispose();
                transitionScreen?.Dispose();
                var (_, originalTransition) = _screenStack.Pop();
                if (!ReferenceEquals(originalTransition, transitionScreen))
                    originalTransition?.Dispose();
            }
            else if (dir is NavigationDirection.Replace)
            {
                if (_screenStack.Count > 0)
                {
                    var policy = ((INavigation)_activeStatus).ExistingTransitionPolicy!.Value;
                    var (screen, departure) = _screenStack.Peek();

                    // 保留策略将返回过渡绑定到新目标; 销毁策略清除栈顶的返回过渡.
                    if (policy == ExistingTransitionPolicy.Preserve && departure is not null)
                        ((IRetargetableTransitionScreen)departure).Retarget(nextScreen);
                    else
                    {
                        departure?.Dispose();
                        _screenStack.Pop();
                        _screenStack.Push(new(screen, null));
                    }
                }

                // 返回过渡处理完成后再销毁旧屏幕与本次替换过渡.
                prevScreen.Dispose();
                transitionScreen?.Dispose();
            }
            else
                throw new NotImplementedException();
        }
        _activeStatus = nextScreen;
        nextScreen.OnActivated();

        // 新屏幕激活后交付 pending 焦点事件; 但注意: OnActivated 可能已经请求下一次导航.
        if (_pendingFocusEvent is { } focusEvent && _navigationRequest is null)
        {
            _pendingFocusEvent = null;
            NotifyFocusEvent(nextScreen, focusEvent);
        }
    }

    public override void Update(GameTime gameTime)
    {
        base.Update(gameTime);

        if (_navigationRequest is not null)
            StartNavigation();

        // 异步目标界面加载完成后交付导航参数
        if (
            _activeStatus
                is NavigationWithAsynchronousTransition { Query: not null } asyncNavigation
            && asyncNavigation.NextScreenTask.IsCompletedSuccessfully
        )
        {
            if (asyncNavigation.NextScreenTask.Result is IQueryAttributable attributable)
                attributable.ApplyQueryAttributes(asyncNavigation.Query);
            _activeStatus = asyncNavigation with { Query = null };
        }

        if (CheckNavigationDone())
            FinalizeNavigation();

        if (_activeStatus is IScreen activeScreen)
            activeScreen.Update(gameTime);
        else if (_activeStatus is INavigationWithTransition navigation)
        {
            if (navigation.TransitionDirection is TransitionDirection.Forward)
                navigation.TransitionScreen.Update(gameTime);
            else if (navigation.TransitionDirection is TransitionDirection.Backward)
                navigation.TransitionScreen.UpdateBackward(gameTime);
            else
                throw new NotImplementedException();
        }
        else
            throw new NotImplementedException();
    }

    public override void Draw(GameTime gameTime)
    {
        base.Draw(gameTime);
        if (_activeStatus is IScreen activeScreen)
            activeScreen.Draw(gameTime);
        else if (_activeStatus is INavigationWithTransition navigation)
            navigation.TransitionScreen.Draw(gameTime);
        else
            throw new NotImplementedException();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Game.Deactivated -= OnGameDeactivated;
            Game.Activated -= OnGameActivated;

            // TODO: 释放栈中所有界面
        }

        base.Dispose(disposing);
    }
}

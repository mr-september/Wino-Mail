using System;
using System.ComponentModel;
using System.Linq;
using System.Numerics;
using CommunityToolkit.WinUI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.MailItem;
using Wino.Extensions;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.WinUI;
using Wino.Mail.WinUI.Controls;

namespace Wino.Controls;

public sealed partial class MailItemDisplayInformationControl : UserControl
{
    public ImagePreviewControl GetImagePreviewControl() => ContactImage;

    /// <summary>
    /// Returns the icon font size for the modern (chip-style) hover action buttons.
    /// </summary>
    public double GetHoverActionFontSizeForInner() => HoverActionSize switch
    {
        HoverActionSize.Large => 20.0,
        _ => 16.0,
    };

    public bool IsRunningHoverAction { get; set; }

    private bool _isPointerOver;

    // Busy animation fields
    private Compositor? _compositor;
    private Visual? _contentVisual;
    private ScalarKeyFrameAnimation? _opacityAnimation;
    private SpriteVisual? _leftBackgroundVisual;
    private INotifyPropertyChanged? _actionItemPropertySource;

    [GeneratedDependencyProperty(DefaultValue = MailListDisplayMode.Spacious)]
    public partial MailListDisplayMode DisplayMode { get; set; }

    [GeneratedDependencyProperty(DefaultValue = true)]
    public partial bool ShowPreviewText { get; set; }

    [GeneratedDependencyProperty(DefaultValue = true)]
    public partial bool IsAvatarVisible { get; set; }

    [GeneratedDependencyProperty(DefaultValue = true)]
    public partial bool IsSubjectVisible { get; set; }

    [GeneratedDependencyProperty(DefaultValue = MailOperation.None)]
    public partial MailOperation LeftHoverAction { get; set; }

    [GeneratedDependencyProperty(DefaultValue = MailOperation.None)]
    public partial MailOperation CenterHoverAction { get; set; }

    [GeneratedDependencyProperty(DefaultValue = MailOperation.None)]
    public partial MailOperation RightHoverAction { get; set; }

    [GeneratedDependencyProperty(DefaultValue = true)]
    public partial bool IsHoverActionsEnabled { get; set; }

    [GeneratedDependencyProperty(DefaultValue = HoverActionSize.Standard)]
    public partial HoverActionSize HoverActionSize { get; set; }

    public event EventHandler<MailOperationPreperationRequest>? HoverActionExecuted;

    [GeneratedDependencyProperty(DefaultValue = Wino.Core.Domain.Enums.TimeFormatPreference.UseLanguageCulture)]
    public partial TimeFormatPreference TimeFormatPreference { get; set; }

    [GeneratedDependencyProperty]
    public partial IMailListItem? ActionItem { get; set; }

    [GeneratedDependencyProperty]
    public partial IMailItemDisplayInformation? MailItemInformation { get; set; }

    [GeneratedDependencyProperty(DefaultValue = false)]
    public partial bool IsThreadExpanderVisible { get; set; }

    public MailItemDisplayInformationControl()
    {
        InitializeComponent();

        // Initialize properties from IPreferencesService for AOT compatibility
        var preferencesService = App.Current.Services.GetRequiredService<IPreferencesService>();

        DisplayMode = preferencesService.MailItemDisplayMode;
        ShowPreviewText = preferencesService.IsShowPreviewEnabled;
        IsAvatarVisible = preferencesService.IsShowSenderPicturesEnabled;
        IsHoverActionsEnabled = preferencesService.IsHoverActionsEnabled;
        TimeFormatPreference = preferencesService.MailTimeFormatPreference;
        LeftHoverAction = preferencesService.LeftHoverAction;
        CenterHoverAction = preferencesService.CenterHoverAction;
        RightHoverAction = preferencesService.RightHoverAction;
        HoverActionSize = preferencesService.HoverActionSize;

        // Apply initial hover-state visuals before first render so the row layout is right.
        UpdateHoverActionAppearance();
        UpdateLayoutForDisplayMode();
        UpdateHoverState(false);

        var compositor = this.Visual().Compositor;

        _leftBackgroundVisual = compositor.CreateSpriteVisual();
        RootContainerVisualWrapper.SetChildVisual(_leftBackgroundVisual);
        MainContentContainer.EnableImplicitAnimation(VisualPropertyType.Offset, 400);

        RootContainer.EnableImplicitAnimation(VisualPropertyType.Offset, 400);
        ContentGrid.EnableImplicitAnimation(VisualPropertyType.Offset, 400);
        ContentStackpanel.EnableImplicitAnimation(VisualPropertyType.Offset, 400);
        IconsContainer.EnableImplicitAnimation(VisualPropertyType.Offset, 400);

        // Initialize shimmer effect compositor
        _compositor = this.Visual().Compositor;
    }

    // React to DP changes that affect hover-action visuals.
    partial void OnHoverActionSizePropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        UpdateHoverActionAppearance();
        UpdateHoverState(_isPointerOver);
    }

    partial void OnIsHoverActionsEnabledPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        UpdateHoverState(_isPointerOver);
    }

    partial void OnLeftHoverActionPropertyChanged(DependencyPropertyChangedEventArgs e) => UpdateHoverActionAppearance();
    partial void OnCenterHoverActionPropertyChanged(DependencyPropertyChangedEventArgs e) => UpdateHoverActionAppearance();
    partial void OnRightHoverActionPropertyChanged(DependencyPropertyChangedEventArgs e) => UpdateHoverActionAppearance();

    partial void OnDisplayModePropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        UpdateLayoutForDisplayMode();
        UpdateHoverState(_isPointerOver);
    }

    partial void OnMailItemInformationPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        if (ActionItem == null && MailItemInformation is IMailListItem mailListItem)
        {
            ActionItem = mailListItem;
        }

        UpdateBusyAnimationState();
    }

    partial void OnActionItemPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        if (_actionItemPropertySource != null)
        {
            _actionItemPropertySource.PropertyChanged -= ActionItemPropertyChanged;
            _actionItemPropertySource = null;
        }

        if (e.NewValue is INotifyPropertyChanged propertyChangedSource)
        {
            _actionItemPropertySource = propertyChangedSource;
            _actionItemPropertySource.PropertyChanged += ActionItemPropertyChanged;
        }

        UpdateBusyAnimationState();
    }

    private void StartBusyAnimation()
    {
        if (_compositor == null) return;

        _contentVisual = ElementCompositionPreview.GetElementVisual(MainContentContainer);

        _opacityAnimation = _compositor.CreateScalarKeyFrameAnimation();
        _opacityAnimation.InsertKeyFrame(0f, 1f);
        _opacityAnimation.InsertKeyFrame(0.5f, 0.4f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.42f, 0f), new Vector2(0.58f, 1f)));
        _opacityAnimation.InsertKeyFrame(1f, 1f, _compositor.CreateCubicBezierEasingFunction(new Vector2(0.42f, 0f), new Vector2(0.58f, 1f)));
        _opacityAnimation.Duration = TimeSpan.FromSeconds(1.0);
        _opacityAnimation.IterationBehavior = AnimationIterationBehavior.Forever;

        _contentVisual.StartAnimation("Opacity", _opacityAnimation);
    }

    private void StopBusyAnimation()
    {
        if (_contentVisual != null)
        {
            _contentVisual.StopAnimation("Opacity");
            _contentVisual.Opacity = 1f;
            _contentVisual = null;
        }

        _opacityAnimation = null;
    }

    private void UpdateBusyAnimationState()
    {
        if (ActionItem?.IsBusy == true)
        {
            StartBusyAnimation();
            return;
        }

        StopBusyAnimation();
    }

    private void ActionItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(IMailListItem.IsBusy))
        {
            UpdateBusyAnimationState();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_actionItemPropertySource != null)
        {
            _actionItemPropertySource.PropertyChanged -= ActionItemPropertyChanged;
            _actionItemPropertySource = null;
        }

        ContactImage.Dispose();
        StopBusyAnimation();
    }

    private void RootContainerVisualWrapperSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_leftBackgroundVisual != null)
        {
            _leftBackgroundVisual.Size = e.NewSize.ToVector2();
        }
    }

    /// <summary>
    /// Toggles the visible top-right region based on DisplayMode (Compact vs Spacious/Medium).
    /// In Compact, only the compact region (with the in-row hover buttons) is shown.
    /// Otherwise the modern region (chip-style buttons + inline status icons) is shown.
    /// </summary>
    private void UpdateLayoutForDisplayMode()
    {
        bool isCompact = DisplayMode == MailListDisplayMode.Compact;

        CompactTopRightArea.Visibility = isCompact ? Visibility.Visible : Visibility.Collapsed;
        ModernTopRightArea.Visibility = isCompact ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// Updates the modern-region chip-button visual properties from the HoverActionSize preference.
    /// Standard = 36x42 with 16px icons and 6px spacing.
    /// Large = 46x52 with 20px icons and 10px spacing.
    /// </summary>
    private void UpdateHoverActionAppearance()
    {
        bool isLarge = HoverActionSize == HoverActionSize.Large;
        double buttonWidth = isLarge ? 46 : 36;
        double buttonHeight = isLarge ? 52 : 42;
        double iconSize = isLarge ? 20 : 16;
        double spacing = isLarge ? 10 : 6;
        Thickness padding = isLarge ? new Thickness(11, 9, 11, 9) : new Thickness(8, 6, 8, 6);

        ModernHoverActionsContainer.Spacing = spacing;

        ApplyModernButtonSizing(ModernFirstActionButton, ModernFirstActionIcon, buttonWidth, buttonHeight, iconSize, padding);
        ApplyModernButtonSizing(ModernSecondActionButton, ModernSecondActionIcon, buttonWidth, buttonHeight, iconSize, padding);
        ApplyModernButtonSizing(ModernThirdActionButton, ModernThirdActionIcon, buttonWidth, buttonHeight, iconSize, padding);
    }

    private static void ApplyModernButtonSizing(Button button, WinoFontIcon icon, double width, double height, double iconSize, Thickness padding)
    {
        button.MinWidth = width;
        button.MinHeight = height;
        button.Padding = padding;
        icon.FontSize = iconSize;
    }

    /// <summary>
    /// Manages the visibility of the two hover-action regions as the pointer enters/exits,
    /// honouring the user's HoverActionSize choice and the master IsHoverActionsEnabled toggle.
    /// </summary>
    private void UpdateHoverState(bool isPointerOver)
    {
        if (!IsHoverActionsEnabled)
        {
            CompactHoverActionButtons.Visibility = Visibility.Collapsed;
            CompactUnreadContainer.Visibility = Visibility.Visible;
            ModernHoverActionsContainer.Visibility = Visibility.Collapsed;
            ModernNonHoverStatusContainer.Visibility = Visibility.Visible;
            return;
        }

        bool isCompact = DisplayMode == MailListDisplayMode.Compact;
        bool shouldShowHover = isPointerOver;

        if (isCompact)
        {
            CompactHoverActionButtons.Visibility = shouldShowHover ? Visibility.Visible : Visibility.Collapsed;
            CompactUnreadContainer.Visibility = shouldShowHover ? Visibility.Collapsed : Visibility.Visible;

            ModernHoverActionsContainer.Visibility = Visibility.Collapsed;
            ModernNonHoverStatusContainer.Visibility = Visibility.Visible;
        }
        else
        {
            CompactHoverActionButtons.Visibility = Visibility.Collapsed;
            CompactUnreadContainer.Visibility = Visibility.Visible;

            ModernHoverActionsContainer.Visibility = shouldShowHover ? Visibility.Visible : Visibility.Collapsed;
            ModernNonHoverStatusContainer.Visibility = shouldShowHover ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void ControlPointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _isPointerOver = true;
        UpdateHoverState(true);
    }

    private void ControlPointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _isPointerOver = false;
        UpdateHoverState(false);
    }

    private void ExecuteHoverAction(MailOperation operation)
    {
        IsRunningHoverAction = true;

        MailOperationPreperationRequest? package = null;

        if (ActionItem is MailItemViewModel mailItemViewModel)
            package = new MailOperationPreperationRequest(operation, mailItemViewModel.MailCopy, toggleExecution: true);

        else if (ActionItem is ThreadMailItemViewModel threadMailItemViewModel)
            package = new MailOperationPreperationRequest(operation, threadMailItemViewModel.ThreadEmails.Select(a => a.MailCopy), toggleExecution: true);

        if (package == null) return;

        HoverActionExecuted?.Invoke(this, package);
    }

    private void FirstActionClicked(object sender, RoutedEventArgs e)
    {
        ExecuteHoverAction(LeftHoverAction);
    }

    private void SecondActionClicked(object sender, RoutedEventArgs e)
    {
        ExecuteHoverAction(CenterHoverAction);
    }

    private void ThirdActionClicked(object sender, RoutedEventArgs e)
    {
        ExecuteHoverAction(RightHoverAction);
    }
}
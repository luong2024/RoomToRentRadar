using System.ComponentModel;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadar.Views;

public partial class ListingChatPage : ContentPage
{
    private readonly ListingChatViewModel _viewModel;
    private CancellationTokenSource? _typingAnimCts;

    public ListingChatPage(ListingChatViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        if (_viewModel.IsAiTyping)
        {
            StartTypingAnimation();
        }

        if (_viewModel.LoadCommand.CanExecute(null))
        {
            _viewModel.LoadCommand.Execute(null);
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        StopTypingAnimation();
        _ = _viewModel.OnDisappearingAsync();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ListingChatViewModel.IsAiTyping))
        {
            return;
        }

        if (_viewModel.IsAiTyping)
        {
            StartTypingAnimation();
        }
        else
        {
            StopTypingAnimation();
        }
    }

    private void StartTypingAnimation()
    {
        StopTypingAnimation();
        _typingAnimCts = new CancellationTokenSource();
        _ = RunTypingLoopAsync(_typingAnimCts.Token);
    }

    private void StopTypingAnimation()
    {
        _typingAnimCts?.Cancel();
        _typingAnimCts?.Dispose();
        _typingAnimCts = null;

        TypingDot1.TranslationY = 0;
        TypingDot2.TranslationY = 0;
        TypingDot3.TranslationY = 0;
        TypingDot1.Opacity = 1;
        TypingDot2.Opacity = 1;
        TypingDot3.Opacity = 1;
    }

    private async Task RunTypingLoopAsync(CancellationToken token)
    {
        var dots = new[] { TypingDot1, TypingDot2, TypingDot3 };
        var index = 0;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var dot = dots[index % dots.Length];
                await Task.WhenAll(
                    dot.TranslateToAsync(0, -5, 180, Easing.SinOut),
                    dot.FadeToAsync(1.0, 180));
                await Task.WhenAll(
                    dot.TranslateToAsync(0, 0, 180, Easing.SinIn),
                    dot.FadeToAsync(0.35, 180));
                index++;
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped cleanly.
        }
    }
}

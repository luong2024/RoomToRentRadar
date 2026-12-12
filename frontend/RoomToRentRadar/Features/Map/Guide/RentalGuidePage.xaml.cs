namespace RoomToRentRadar.Features.Map.Guide;

public partial class RentalGuidePage : ContentPage
{
    public RentalGuidePage()
    {
        InitializeComponent();
        BindableLayout.SetItemsSource(ArticleList, RentalGuideContent.Articles);
    }

    public void Prepare() => ShowList();

    private async void OnReadArticleClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: RentalGuideArticle article }) return;

        ArticleDetail.BindingContext = article;
        ArticleListScroll.IsVisible = false;
        ArticleDetailScroll.IsVisible = true;
        BackButton.Text = "‹  Cẩm nang";
        await ArticleDetailScroll.ScrollToAsync(0, 0, false);
    }

    private async void OnBackClicked(object? sender, EventArgs e)
    {
        if (ArticleDetailScroll.IsVisible) ShowList();
        else if (Navigation.ModalStack.LastOrDefault() == this) await Navigation.PopModalAsync();
    }

    protected override bool OnBackButtonPressed()
    {
        if (!ArticleDetailScroll.IsVisible) return base.OnBackButtonPressed();
        ShowList();
        return true;
    }

    private void ShowList()
    {
        ArticleDetailScroll.IsVisible = false;
        ArticleListScroll.IsVisible = true;
        BackButton.Text = "‹  Bản đồ";
    }
}

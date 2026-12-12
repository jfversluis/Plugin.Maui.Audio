namespace Plugin.Maui.Audio.Sample.Pages;

public partial class PlayAudioBehaviorPage : ContentPage
{
	readonly ViewModels.PlayAudioBehaviorPageViewModel viewModel;

	public PlayAudioBehaviorPage(ViewModels.PlayAudioBehaviorPageViewModel viewModel)
	{
		InitializeComponent();

		BindingContext = this.viewModel = viewModel;
	}

	void OnPlaybackFailed(object sender, PlayAudioBehaviorErrorEventArgs e)
	{
		viewModel.Status = $"Playback failed: {e.Exception?.Message ?? e.PlayerError?.ToString()}";
	}
}

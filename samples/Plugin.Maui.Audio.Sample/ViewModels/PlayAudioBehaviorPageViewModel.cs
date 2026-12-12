namespace Plugin.Maui.Audio.Sample.ViewModels;

public class PlayAudioBehaviorPageViewModel : BaseViewModel
{
	string audioFile = "ukelele.mp3";
	string status = "Tap a view to play audio.";

	public PlayAudioBehaviorPageViewModel()
	{
		SelectFileCommand = new Command<string>(file =>
		{
			AudioFile = file;
			Status = $"AudioFile set to '{file}'.";
		});
	}

	public Command<string> SelectFileCommand { get; }

	public string AudioFile
	{
		get => audioFile;
		set
		{
			audioFile = value;
			NotifyPropertyChanged();
		}
	}

	public string Status
	{
		get => status;
		set
		{
			status = value;
			NotifyPropertyChanged();
		}
	}
}

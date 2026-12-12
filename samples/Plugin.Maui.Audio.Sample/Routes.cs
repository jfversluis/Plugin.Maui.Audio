namespace Plugin.Maui.Audio.Sample;

public static class Routes
{
	public static class AudioRecorder
	{
		public const string RouteName = "audio-recorder";
	}

	public static class AudioStreamer
	{
		public const string RouteName = "audio-streamer";
	}

	public static class PlayAudioBehavior
	{
		public const string RouteName = "play-audio-behavior";
	}

	public static class MusicPlayer
	{
		public const string RouteName = "music-player";

		public static class Arguments
		{
			public const string Music = "music";
		}
	}
}
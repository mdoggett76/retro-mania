using System.Net;
using System.Text;
using Mania.Common.Ai;
using RetroMania.Core.Ai;

namespace RetroMania.Tests;

public class VoiceTests
{
    private const int Rate = 16000;

    /// <summary>Sound of one loudness for a time, as 16-bit mono.</summary>
    private static byte[] Sound(double seconds, short level)
    {
        var pcm = new byte[(int)(seconds * Rate) * 2];
        for (var i = 0; i < pcm.Length; i += 2)
            BitConverter.TryWriteBytes(pcm.AsSpan(i), level);
        return pcm;
    }

    [Fact]
    public void Recording_stops_after_a_pause_that_follows_speech()
    {
        var end = new SpeechEnd(Rate);

        Assert.False(end.Add(Sound(2, 50)));       // quiet before speaking: still waiting
        Assert.False(end.Add(Sound(1.5, 5000)));   // speaking
        Assert.False(end.Add(Sound(1.0, 50)));     // a short pause isn't the end
        Assert.False(end.Add(Sound(0.5, 5000)));
        Assert.True(end.Add(Sound(1.4, 50)));      // a longer one is
        Assert.True(end.Heard);
    }

    [Fact]
    public void Recording_gives_up_when_nothing_is_said_and_stops_at_the_longest_time()
    {
        var silent = new SpeechEnd(Rate);
        Assert.False(silent.Add(Sound(5, 50)));
        Assert.True(silent.Add(Sound(1.1, 50)));
        Assert.False(silent.Heard);

        var chatty = new SpeechEnd(Rate);
        Assert.False(chatty.Add(Sound(19, 5000)));
        Assert.True(chatty.Add(Sound(1.1, 5000)));
    }

    [Fact]
    public void Sound_becomes_a_wav_file()
    {
        var wav = SpeechEnd.Wav(Sound(0.5, 100), Rate);

        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVEfmt ", Encoding.ASCII.GetString(wav, 8, 8));
        Assert.Equal(Rate, BitConverter.ToInt32(wav, 24));
        Assert.Equal(16000, BitConverter.ToInt32(wav, 40));
        Assert.Equal(44 + 16000, wav.Length);
    }

    [Fact]
    public void A_long_answer_is_read_only_as_far_as_a_sentence_end()
    {
        Assert.Equal("You have 12 racing games.", SpeechEnd.ForSpeaking("You have **12**\nracing   games."));
        var spoken = SpeechEnd.ForSpeaking(string.Concat(Enumerable.Repeat("This is a sentence. ", 60)));
        Assert.True(spoken.Length <= 600);
        Assert.EndsWith("sentence.", spoken, StringComparison.Ordinal);
    }

    private sealed class Web(Func<HttpRequestMessage, string, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            reply(request, Encoding.Latin1.GetString(await request.Content!.ReadAsByteArrayAsync(ct)));
    }

    [Fact]
    public async Task The_ai_service_hears_a_recording_and_speaks_words()
    {
        var web = new Web((request, body) =>
        {
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            if (request.RequestUri!.AbsolutePath.EndsWith("/audio/transcriptions", StringComparison.Ordinal))
            {
                Assert.Contains("name=file; filename=question.wav", body.Replace("\"", ""), StringComparison.Ordinal);
                Assert.Contains("gpt-4o-transcribe", body, StringComparison.Ordinal);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"text":" What should I play tonight? "}""") };
            }
            Assert.EndsWith("/audio/speech", request.RequestUri.AbsolutePath, StringComparison.Ordinal);
            Assert.Contains("\"response_format\":\"wav\"", body, StringComparison.Ordinal);
            Assert.Contains("\"voice\":\"alloy\"", body, StringComparison.Ordinal);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
        });
        var chat = new OpenAiChat(new HttpClient(web), "OpenAI", "https://api.openai.com/v1", "k", "gpt");
        var models = VoiceModels.Usual;

        Assert.Equal("What should I play tonight?", await chat.TranscribeAsync(SpeechEnd.Wav(Sound(0.1, 100), Rate), models.Listen, CancellationToken.None));
        Assert.Equal([1, 2, 3], await chat.SpeechAsync("Hello", models.Speak, models.Voice, CancellationToken.None));
    }

    [Fact]
    public async Task The_ai_voice_needs_a_key_and_says_so()
    {
        var chat = new OpenAiChat(new HttpClient(new Web((_, _) => new HttpResponseMessage(HttpStatusCode.OK))), "OpenAI", "https://api.openai.com/v1", "", "gpt");

        var e = await Assert.ThrowsAsync<AiChatException>(() => chat.TranscribeAsync([1], "m", CancellationToken.None));
        Assert.Contains("API key", e.Message, StringComparison.Ordinal);
    }
}

public class OtherModelsTests
{
    [Fact]
    public void A_services_models_are_sorted_by_what_they_do()
    {
        var found = OtherModels.From(["gpt-6.2", "gpt-4o-transcribe", "whisper-1", "gpt-4o-mini-tts", "tts-1", "gpt-image-2", "dall-e-3", "text-embedding-3-small"]);

        Assert.Equal(["gpt-4o-transcribe", "whisper-1"], found.Listen);
        Assert.Equal(["gpt-4o-mini-tts", "tts-1"], found.Speak);
        Assert.Equal(["gpt-image-2", "dall-e-3"], found.Picture);
    }

    [Fact]
    public void A_drop_down_always_offers_what_is_chosen_and_falls_back_to_the_usual_names()
    {
        Assert.Equal(["my-model", "a", "b"], OtherModels.Choices(["a", "b"], "my-model", "usual"));
        Assert.Equal(["a", "b"], OtherModels.Choices(["a", "b"], "b", "usual"));
        Assert.Equal(["usual"], OtherModels.Choices([], "usual", "usual"));
        Assert.Equal(["usual"], OtherModels.Choices(null, "", "usual"));
        Assert.Contains("alloy", OtherModels.Voices);
    }

    [Fact]
    public async Task The_service_is_asked_for_every_model_not_only_the_chat_ones()
    {
        var web = new FakeWeb("""{"data":[{"id":"gpt-6.2"},{"id":"tts-1"},{"id":"whisper-1"},{"id":"gpt-image-2"}]}""");
        var chat = new OpenAiChat(new HttpClient(web), "OpenAI", "https://api.openai.com/v1", "k", "gpt");

        var found = await chat.OtherModelsAsync(CancellationToken.None);

        Assert.Equal(["whisper-1"], found.Listen);
        Assert.Equal(["tts-1"], found.Speak);
        Assert.Equal(["gpt-image-2"], found.Picture);
        Assert.Equal(["gpt-6.2"], await chat.ModelsAsync(CancellationToken.None));
    }

    private sealed class FakeWeb(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
    }
}

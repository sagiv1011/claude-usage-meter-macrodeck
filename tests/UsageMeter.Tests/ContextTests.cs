using NUnit.Framework;
using UsageMeter.Usage;

namespace UsageMeter.Tests;

[TestFixture]
public sealed class ConversationContextTests
{
	private static readonly DateTime Now = DateTime.UtcNow;

	private string _root = string.Empty;

	[SetUp]
	public void CreateFolders()
	{
		_root = Directory.CreateTempSubdirectory("usage-meter-context-").FullName;
		Directory.CreateDirectory(Path.Combine(_root, "projects", "p"));
		Directory.CreateDirectory(Path.Combine(_root, "claude-code-sessions", "account"));
	}

	[TearDown]
	public void DeleteFolders() => Directory.Delete(_root, recursive: true);

	private static string Answer(string model, long tokens) =>
		"{\"type\":\"assistant\",\"cwd\":\"/work/app\",\"message\":{\"model\":\"" + model + "\",\"usage\":{\"input_tokens\":" + tokens + "}}}";

	private string Transcript(string id, DateTime written, params string[] lines)
	{
		var path = Path.Combine(_root, "projects", "p", id + ".jsonl");
		File.WriteAllText(path, string.Join('\n', lines) + "\n");
		File.SetLastWriteTimeUtc(path, written);
		return path;
	}

	private void Desktop(string id, DateTime focused, string model = "claude-sonnet-5-5", bool archived = false)
	{
		var milliseconds = new DateTimeOffset(focused).ToUnixTimeMilliseconds();
		var path = Path.Combine(_root, "claude-code-sessions", "account", id + ".json");
		File.WriteAllText(path, $$$"""{"cliSessionId":"{{{id}}}","model":"{{{model}}}","cwd":"/work/app","lastFocusedAt":{{{milliseconds}}},"isArchived":{{{(archived ? "true" : "false")}}}}""");
		File.SetLastWriteTimeUtc(path, focused);
	}

	private TranscriptReader Reader() => new(
		Path.Combine(_root, "projects"),
		new DesktopSessions(() => [_root]),
		new ContextWindows(_root, _ => null));

	private static async Task<SessionInfo?> Read(TranscriptReader reader) =>
		(await reader.ReadAsync(CancellationToken.None)).Snapshot?.Session;

	[Test]
	public async Task The_focused_conversation_wins_over_the_last_written_one_and_follows_a_switch()
	{
		Transcript("first", Now.AddMinutes(-30), Answer("claude-sonnet-5-5", 10_000));
		Transcript("second", Now, Answer("claude-sonnet-5-5", 20_000));
		Desktop("first", Now.AddMinutes(-1));
		Desktop("second", Now.AddMinutes(-5));
		var reader = Reader();

		Assert.That((await Read(reader))!.ContextTokens, Is.EqualTo(10_000));

		Desktop("second", Now);
		var (snapshot, changed) = await reader.ReadAsync(CancellationToken.None);

		Assert.That(changed, Is.True);
		Assert.That(snapshot!.Session!.ContextTokens, Is.EqualTo(20_000));
	}

	[Test]
	public async Task A_newer_terminal_conversation_is_shown()
	{
		Transcript("app", Now.AddMinutes(-30), Answer("claude-sonnet-5-5", 10_000));
		Transcript("terminal", Now, Answer("claude-sonnet-5-5", 30_000));
		Desktop("app", Now.AddMinutes(-20));

		Assert.That((await Read(Reader()))!.ContextTokens, Is.EqualTo(30_000));
	}

	[Test]
	public async Task A_new_conversation_without_an_answer_shows_no_tokens()
	{
		Transcript("old", Now.AddMinutes(-30), Answer("claude-sonnet-5-5", 10_000));
		Desktop("old", Now.AddMinutes(-30));
		var reader = Reader();
		await Read(reader);

		Desktop("new", Now);
		var session = await Read(reader);

		Assert.That(session!.ContextTokens, Is.Null);
		Assert.That(session.Project, Is.EqualTo("app"));
		Assert.That(WindowDisplay.FromContext(session).PercentText, Is.EqualTo("--"));
	}

	[Test]
	public async Task After_a_compaction_the_smaller_context_is_shown()
	{
		Transcript("c", Now, Answer("claude-sonnet-5-5", 400_000),
			"""{"type":"system","subtype":"compact_boundary","compactMetadata":{"preTokens":400000,"postTokens":30000}}""");
		Desktop("c", Now);

		Assert.That((await Read(Reader()))!.ContextTokens, Is.EqualTo(30_000));
	}

	[Test]
	public async Task The_auto_compact_window_set_for_the_selected_model_is_used()
	{
		File.WriteAllText(Path.Combine(_root, "settings.json"),
			"""{"modelSettings":{"claude-sonnet-5-5":{"autoCompactWindow":500000}}}""");
		Transcript("s", Now, Answer("claude-sonnet-5-5", 100_000));
		Desktop("s", Now);
		var reader = Reader();

		var meter = WindowDisplay.FromContext(await Read(reader));
		Assert.That(meter.Detail, Is.EqualTo("100k/500k"));
		Assert.That(meter.PercentText, Is.EqualTo("20%"));

		Desktop("s", Now.AddSeconds(1), "claude-opus-5-6");
		var switched = await Read(reader);
		Assert.That(switched!.Model, Is.EqualTo("Opus 5.6"));
		Assert.That(switched.Window, Is.EqualTo(400_000));
	}

	[TestCase("claude-opus-5-6", 1_000_000)]
	[TestCase("claude-sonnet-5-6", 1_000_000)]
	[TestCase("claude-haiku-5-5", 1_000_000)]
	[TestCase("claude-fable-5-2", 1_000_000)]
	[TestCase("claude-opus-4-7", 1_000_000)]
	[TestCase("claude-opus-4-6", 200_000)]
	[TestCase("claude-sonnet-4-6[1m]", 1_000_000)]
	[TestCase("claude-sonnet-4-5-20250929", 200_000)]
	[TestCase("claude-opus-4-20250514", 200_000)]
	[TestCase("claude-haiku-4-5", 200_000)]
	public void Models_have_their_own_window(string model, long window)
	{
		Assert.That(ContextWindows.NativeWindow(model), Is.EqualTo(window));
	}

	[TestCase("""{"autoCompactWindow":"300k"}""", 300_000)]
	[TestCase("""{"autoCompactWindow":400}""", 400_000)]
	[TestCase("""{"autoCompactWindow":"2M"}""", 1_000_000)]
	[TestCase("""{"env":{"CLAUDE_CODE_AUTO_COMPACT_WINDOW":"250000"},"autoCompactWindow":300000}""", 250_000)]
	[TestCase("""{"env":{"CLAUDE_CODE_DISABLE_1M_CONTEXT":"1"}}""", 200_000)]
	[TestCase("""{"autoCompactWindow":"auto"}""", 400_000)]
	[TestCase("""{"modelSettings":{"claude-sonnet-5-6":{"autoCompactWindow":"auto"}},"autoCompactWindow":300000}""", 400_000)]
	[TestCase("""{}""", 400_000)]
	[TestCase("not json", 400_000)]
	public void Settings_change_the_window(string json, long window)
	{
		File.WriteAllText(Path.Combine(_root, "settings.json"), json);

		var resolved = new ContextWindows(_root, _ => null).Resolve("claude-sonnet-5-6", null, 1_000);

		Assert.That(resolved, Is.EqualTo(window));
	}

	[TestCase("claude-sonnet-5-6", 450_000, 1_000_000)]
	[TestCase("claude-opus-4-6", 100_000, 200_000)]
	[TestCase("claude-opus-4-6[1m]", 100_000, 400_000)]
	public void Auto_is_400k_on_1M_models_until_the_conversation_passes_it(string model, long tokens, long window)
	{
		Assert.That(new ContextWindows(_root, _ => null).Resolve(model, null, tokens), Is.EqualTo(window));
	}

	[Test]
	public void The_claude_link_counts_as_handled_with_a_registry_command_or_the_desktop_app_folder()
	{
		var missing = Path.Combine(_root, "not-installed");

		Assert.That(OpenClaudeAction.IsHandledOnWindows(true, [missing]), Is.True);
		Assert.That(OpenClaudeAction.IsHandledOnWindows(false, [missing, _root]), Is.True);
		Assert.That(OpenClaudeAction.IsHandledOnWindows(false, [missing]), Is.False);
	}

	[Test]
	public void Project_settings_override_user_settings()
	{
		var project = Path.Combine(_root, "work");
		Directory.CreateDirectory(Path.Combine(project, ".claude"));
		File.WriteAllText(Path.Combine(_root, "settings.json"), """{"autoCompactWindow":300000}""");
		File.WriteAllText(Path.Combine(project, ".claude", "settings.local.json"), """{"autoCompactWindow":600000}""");

		Assert.That(new ContextWindows(_root, _ => null).Resolve("claude-sonnet-5-6", project, 1_000), Is.EqualTo(600_000));
	}

	[Test]
	public void A_conversation_beyond_an_assumed_200k_window_is_measured_against_1M()
	{
		Assert.That(new ContextWindows(_root, _ => null).Resolve("claude-opus-4-6", null, 450_000), Is.EqualTo(1_000_000));
	}
}

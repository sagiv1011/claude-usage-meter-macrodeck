using System.Globalization;
using System.Text.Json;

namespace UsageMeter.Usage;

/// <summary>
/// The context window of a conversation: the auto-compact window the user set in Claude Code (read only), or
/// else what Claude Code's "auto" uses, which is 400k on 1M models and the model's own window on the others.
/// </summary>
public sealed class ContextWindows
{
	private const long Standard = 200_000;
	private const long Large = 1_000_000;
	private const long AutoOnLarge = 400_000;
	private const long SmallestAutoCompact = 100_000;
	private const long Auto = 0;
	private const string AutoCompactVariable = "CLAUDE_CODE_AUTO_COMPACT_WINDOW";
	private const string DisableLargeVariable = "CLAUDE_CODE_DISABLE_1M_CONTEXT";

	private readonly string _configDirectory;
	private readonly Func<string, string?> _environment;

	public ContextWindows(string configDirectory, Func<string, string?>? environment = null)
	{
		_configDirectory = configDirectory;
		_environment = environment ?? Environment.GetEnvironmentVariable;
	}

	public long Resolve(string? modelId, string? projectDirectory, long tokens)
	{
		var settings = ReadSettings(projectDirectory);
		try
		{
			var model = NativeWindow(modelId);
			if (Variable(settings, DisableLargeVariable) is "1" or "true")
			{
				model = Standard;
			}
			else if (tokens > model)
			{
				model = Large;
			}

			var chosen = Size(Variable(settings, AutoCompactVariable)) ?? FromSettings(settings, BaseId(modelId));
			if (chosen is { } window && window != Auto)
			{
				return Math.Min(window, model);
			}

			// Some sessions run past the auto window, so a conversation that already has is measured against the model's.
			return model == Large && tokens <= AutoOnLarge ? AutoOnLarge : model;
		}
		finally
		{
			settings.ForEach(document => document.Dispose());
		}
	}

	/// <summary>
	/// Sonnet 5, Opus 4.7, Haiku 5.5 and newer run at 1M in Claude Code, as does any model marked
	/// <c>[1m]</c>. Older ones run at 200k. A family not listed here is assumed to be a new one.
	/// </summary>
	public static long NativeWindow(string? modelId)
	{
		if (modelId is null || modelId.Contains("[1m]", StringComparison.OrdinalIgnoreCase))
		{
			return modelId is null ? Standard : Large;
		}

		var parts = BaseId(modelId)!.Split('-', StringSplitOptions.RemoveEmptyEntries);
		var numbers = parts.Where(part => part.All(char.IsAsciiDigit)).Select(part => int.Parse(part, CultureInfo.InvariantCulture)).ToList();
		var version = new Version(numbers.ElementAtOrDefault(0), numbers.ElementAtOrDefault(1));
		var first = parts.Contains("opus") ? new Version(4, 7)
			: parts.Contains("sonnet") ? new Version(5, 0)
			: parts.Contains("haiku") ? new Version(5, 5)
			: new Version(0, 0);
		return version >= first ? Large : Standard;
	}

	/// <summary>The id without the <c>[1m]</c> marker and the release date.</summary>
	private static string? BaseId(string? modelId)
	{
		if (modelId is null)
		{
			return null;
		}

		var bracket = modelId.IndexOf('[', StringComparison.Ordinal);
		var id = bracket >= 0 ? modelId[..bracket] : modelId;
		return string.Join('-', id.Split('-').Where(part => !(part.Length == 8 && part.All(char.IsAsciiDigit))));
	}

	/// <summary>The settings files that apply to a conversation, the strongest first.</summary>
	private List<JsonDocument> ReadSettings(string? projectDirectory)
	{
		var paths = new List<string>();
		if (!string.IsNullOrWhiteSpace(projectDirectory))
		{
			paths.Add(Path.Combine(projectDirectory, ".claude", "settings.local.json"));
			paths.Add(Path.Combine(projectDirectory, ".claude", "settings.json"));
		}

		paths.Add(Path.Combine(_configDirectory, "settings.json"));

		var documents = new List<JsonDocument>();
		foreach (var path in paths)
		{
			try
			{
				if (!File.Exists(path))
				{
					continue;
				}

				using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
				var document = JsonDocument.Parse(stream);
				if (document.RootElement.ValueKind == JsonValueKind.Object)
				{
					documents.Add(document);
				}
				else
				{
					document.Dispose();
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
			{
				// An unreadable settings file is the same as one that does not set a window.
			}
		}

		return documents;
	}

	private string? Variable(List<JsonDocument> settings, string name)
	{
		if (_environment(name) is { Length: > 0 } value)
		{
			return value;
		}

		foreach (var document in settings)
		{
			if (Object(document.RootElement, "env") is { } env
				&& env.TryGetProperty(name, out var entry)
				&& entry.ValueKind == JsonValueKind.String)
			{
				return entry.GetString();
			}
		}

		return null;
	}

	private static long? FromSettings(List<JsonDocument> settings, string? baseId)
	{
		foreach (var document in settings)
		{
			var root = document.RootElement;
			if (Object(root, "modelSettings") is { } models)
			{
				foreach (var entry in models.EnumerateObject())
				{
					if (BaseId(entry.Name) == baseId && AutoCompactWindow(entry.Value) is { } forModel)
					{
						return forModel;
					}
				}
			}

			if (AutoCompactWindow(root) is { } forAll)
			{
				return forAll;
			}
		}

		return null;
	}

	private static JsonElement? Object(JsonElement element, string name) =>
		element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : null;

	private static long? AutoCompactWindow(JsonElement element)
	{
		if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("autoCompactWindow", out var value))
		{
			return null;
		}

		return value.ValueKind switch
		{
			JsonValueKind.String when value.GetString() == "auto" => Auto,
			JsonValueKind.Number => Size(value.GetRawText()),
			JsonValueKind.String => Size(value.GetString()),
			_ => null,
		};
	}

	/// <summary>"500k", "1M", 500000 and 500 (thousands) are all sizes Claude Code accepts.</summary>
	private static long? Size(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return null;
		}

		var trimmed = text.Trim();
		var unit = char.ToLowerInvariant(trimmed[^1]) switch { 'k' => 1_000, 'm' => 1_000_000, _ => 1 };
		if (!double.TryParse(unit == 1 ? trimmed : trimmed[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
		{
			return null;
		}

		if (unit == 1 && number is >= 100 and <= 1000)
		{
			unit = 1_000;
		}

		var size = number * unit;
		return size is >= SmallestAutoCompact and <= long.MaxValue ? (long)size : null;
	}
}

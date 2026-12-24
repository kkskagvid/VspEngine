using System.Globalization;

namespace Vsp.Shared;

internal sealed class YamlNode
{
	private YamlNode(YamlKind kind)
	{
		Kind = kind;
	}

	public YamlKind Kind { get; }

	/// <summary>The logical text of a scalar (quotes already removed).</summary>
	public string Scalar { get; private set; } = string.Empty;

	/// <summary>What the scalar's text means when it was not quoted.</summary>
	public YamlScalarType ScalarType { get; private set; } = YamlScalarType.Null;

	public List<KeyValuePair<string, YamlNode>> Members { get; } = new List<KeyValuePair<string, YamlNode>>();

	public List<YamlNode> Items { get; } = new List<YamlNode>();

	public bool IsScalar => Kind == YamlKind.Scalar;
	public bool IsMapping => Kind == YamlKind.Mapping;
	public bool IsSequence => Kind == YamlKind.Sequence;
	public int MemberCount => Members.Count;
	public int ItemCount => Items.Count;

	public static YamlNode NewMapping() => new YamlNode(YamlKind.Mapping);

	public static YamlNode NewSequence() => new YamlNode(YamlKind.Sequence);

	/// <summary>A scalar whose text is a STRING (a version number written this way is quoted on output).</summary>
	public static YamlNode NewScalar(string text) =>
		new YamlNode(YamlKind.Scalar) { Scalar = text ?? string.Empty, ScalarType = YamlScalarType.String };

	public static YamlNode NewString(string text) => NewScalar(text);

	public static YamlNode NewBoolean(bool value) =>
		new YamlNode(YamlKind.Scalar)
		{
			Scalar = value ? "true" : "false",
			ScalarType = YamlScalarType.Boolean,
		};

	public static YamlNode NewNumber(float value) =>
		new YamlNode(YamlKind.Scalar)
		{
			Scalar = value.ToString("R", CultureInfo.InvariantCulture),
			ScalarType = YamlScalarType.Number,
		};

	public static YamlNode NewInteger(long value) =>
		new YamlNode(YamlKind.Scalar)
		{
			Scalar = value.ToString(CultureInfo.InvariantCulture),
			ScalarType = YamlScalarType.Number,
		};

	public static YamlNode NewNull() =>
		new YamlNode(YamlKind.Scalar) { Scalar = string.Empty, ScalarType = YamlScalarType.Null };

	/// <summary>A scalar the READER produced: its type is what the unquoted text looks like.</summary>
	internal static YamlNode NewParsedScalar(string text, bool wasQuoted)
	{
		YamlNode value = new YamlNode(YamlKind.Scalar) { Scalar = text ?? string.Empty };
		value.ScalarType = wasQuoted ? YamlScalarType.String : ClassifyScalar(value.Scalar);
		return value;
	}

	private static YamlScalarType ClassifyScalar(string text)
	{
		if (text.Length == 0 || text == "~" || text == "null")
		{
			return YamlScalarType.Null;
		}
		if (bool.TryParse(text, out _))
		{
			return YamlScalarType.Boolean;
		}
		if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
		{
			return YamlScalarType.Number;
		}
		return YamlScalarType.String;
	}

	/// <summary>Sets a member, replacing one of the same name in place.</summary>
	public YamlNode Set(string key, YamlNode value)
	{
		if (string.IsNullOrEmpty(key) || value == null)
		{
			return this;
		}

		for (int memberIndex = 0; memberIndex < Members.Count; ++memberIndex)
		{
			if (string.Equals(Members[memberIndex].Key, key, StringComparison.Ordinal))
			{
				Members[memberIndex] = new KeyValuePair<string, YamlNode>(key, value);
				return this;
			}
		}

		Members.Add(new KeyValuePair<string, YamlNode>(key, value));
		return this;
	}

	public YamlNode Add(YamlNode value)
	{
		if (value != null)
		{
			Items.Add(value);
		}
		return this;
	}

	/// <summary>The member with the given name, or null.</summary>
	public YamlNode? GetMember(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return null;
		}

		for (int memberIndex = 0; memberIndex < Members.Count; ++memberIndex)
		{
			if (string.Equals(Members[memberIndex].Key, key, StringComparison.Ordinal))
			{
				return Members[memberIndex].Value;
			}
		}
		return null;
	}

	/// <summary>The item at the given position, or null.</summary>
	public YamlNode? GetItem(int itemIndex) =>
		itemIndex >= 0 && itemIndex < Items.Count ? Items[itemIndex] : null;

	public string GetString(string fallback = "") => IsScalar ? Scalar : fallback;

	public bool TryGetBoolean(out bool value)
	{
		value = false;
		return IsScalar && bool.TryParse(Scalar, out value);
	}

	public bool TryGetNumber(out float value)
	{
		value = 0.0f;
		return IsScalar && float.TryParse(Scalar, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
	}

	public bool TryGetInteger(out int value)
	{
		value = 0;
		return IsScalar && int.TryParse(Scalar, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
	}

	public bool TryGetLong(out long value)
	{
		value = 0;
		return IsScalar && long.TryParse(Scalar, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
	}
}

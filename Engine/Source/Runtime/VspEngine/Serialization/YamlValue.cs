using System;
using System.Collections.Generic;
using System.Globalization;

namespace VspEditor.Serialization
{
	/// <summary>What a YAML node IS.</summary>
	public enum YamlValueKind
	{
		Scalar,
		Mapping,
		Sequence,
	}

	/// <summary>
	/// The scalar types the editor's YAML subset tells apart. A scalar is stored as
	/// its LOGICAL text, and the type is kept next to it so a round trip can write a
	/// number back as a number and a string that looks like one back as a string.
	/// </summary>
	public enum YamlScalarType
	{
		Null,
		String,
		Boolean,
		Number,
	}

	/// <summary>
	/// ONE VALUE OF A YAML DOCUMENT: a scalar, a mapping (keys to values, in the
	/// order they were written) or a sequence (values, in order).
	///
	/// It is deliberately small. The editor's files only need nested mappings,
	/// block sequences, and scalars; anchors, aliases, tags, flow collections and
	/// multi-line strings are NOT part of the subset and are refused by the reader
	/// rather than half-supported. Keeping the model this narrow is what lets the
	/// reader be a page of code instead of a specification.
	///
	/// A mapping keeps its member ORDER, because a file a person edits should come
	/// back in the order they wrote it.
	/// </summary>
	public sealed class YamlValue
	{
		private readonly List<KeyValuePair<string, YamlValue>> members = new List<KeyValuePair<string, YamlValue>>();
		private readonly List<YamlValue> items = new List<YamlValue>();

		private YamlValue(YamlValueKind kind)
		{
			Kind = kind;
		}

		/// <summary>Whether this value is a scalar, a mapping or a sequence.</summary>
		public YamlValueKind Kind { get; }

		/// <summary>The logical text of a scalar (quotes already removed).</summary>
		public string Scalar { get; private set; } = string.Empty;

		/// <summary>What the scalar's text means, when it is not quoted.</summary>
		public YamlScalarType ScalarType { get; private set; } = YamlScalarType.Null;

		/// <summary>The members of a mapping, in written order.</summary>
		public IReadOnlyList<KeyValuePair<string, YamlValue>> Members => members;

		/// <summary>The items of a sequence, in written order.</summary>
		public IReadOnlyList<YamlValue> Items => items;

		public bool IsScalar => Kind == YamlValueKind.Scalar;
		public bool IsMapping => Kind == YamlValueKind.Mapping;
		public bool IsSequence => Kind == YamlValueKind.Sequence;
		public int MemberCount => members.Count;
		public int ItemCount => items.Count;

		// -----------------------------------------------------------------
		// Construction
		// -----------------------------------------------------------------

		public static YamlValue NewMapping() => new YamlValue(YamlValueKind.Mapping);

		public static YamlValue NewSequence() => new YamlValue(YamlValueKind.Sequence);

		public static YamlValue NewString(string text) =>
			new YamlValue(YamlValueKind.Scalar) { Scalar = text ?? string.Empty, ScalarType = YamlScalarType.String };

		public static YamlValue NewBoolean(bool value) =>
			new YamlValue(YamlValueKind.Scalar)
			{
				Scalar = value ? "true" : "false",
				ScalarType = YamlScalarType.Boolean,
			};

		public static YamlValue NewNumber(float value) =>
			new YamlValue(YamlValueKind.Scalar)
			{
				Scalar = value.ToString("R", CultureInfo.InvariantCulture),
				ScalarType = YamlScalarType.Number,
			};

		public static YamlValue NewInteger(int value) =>
			new YamlValue(YamlValueKind.Scalar)
			{
				Scalar = value.ToString(CultureInfo.InvariantCulture),
				ScalarType = YamlScalarType.Number,
			};

		/// <summary>An empty value - a key with nothing after it.</summary>
		public static YamlValue NewNull() =>
			new YamlValue(YamlValueKind.Scalar) { Scalar = string.Empty, ScalarType = YamlScalarType.Null };

		/// <summary>
		/// A scalar the READER produced: its type is what the unquoted text looks
		/// like, or String when it was quoted.
		/// </summary>
		internal static YamlValue NewParsedScalar(string text, bool wasQuoted)
		{
			YamlValue value = new YamlValue(YamlValueKind.Scalar) { Scalar = text ?? string.Empty };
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

		// -----------------------------------------------------------------
		// Building and reading a mapping
		// -----------------------------------------------------------------

		/// <summary>Sets a member, replacing one of the same name in place.</summary>
		public YamlValue Set(string key, YamlValue value)
		{
			if (string.IsNullOrEmpty(key) || value == null)
			{
				return this;
			}

			for (int memberIndex = 0; memberIndex < members.Count; ++memberIndex)
			{
				if (string.Equals(members[memberIndex].Key, key, StringComparison.Ordinal))
				{
					members[memberIndex] = new KeyValuePair<string, YamlValue>(key, value);
					return this;
				}
			}

			members.Add(new KeyValuePair<string, YamlValue>(key, value));
			return this;
		}

		/// <summary>Appends an item to a sequence.</summary>
		public YamlValue Add(YamlValue value)
		{
			if (value != null)
			{
				items.Add(value);
			}
			return this;
		}

		/// <summary>The member with the given name, or null.</summary>
		public YamlValue? GetMember(string key)
		{
			if (string.IsNullOrEmpty(key))
			{
				return null;
			}

			for (int memberIndex = 0; memberIndex < members.Count; ++memberIndex)
			{
				if (string.Equals(members[memberIndex].Key, key, StringComparison.Ordinal))
				{
					return members[memberIndex].Value;
				}
			}
			return null;
		}

		/// <summary>The item at the given position, or null.</summary>
		public YamlValue? GetItem(int itemIndex) =>
			itemIndex >= 0 && itemIndex < items.Count ? items[itemIndex] : null;

		public string GetString(string fallback = "") =>
			IsScalar ? Scalar : fallback;

		public bool TryGetBoolean(out bool value)
		{
			value = false;
			if (!IsScalar)
			{
				return false;
			}
			return bool.TryParse(Scalar, out value);
		}

		public bool TryGetNumber(out float value)
		{
			value = 0.0f;
			if (!IsScalar)
			{
				return false;
			}
			return float.TryParse(Scalar, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
		}

		public bool TryGetInteger(out int value)
		{
			value = 0;
			if (!IsScalar)
			{
				return false;
			}
			return int.TryParse(Scalar, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
		}
	}
}

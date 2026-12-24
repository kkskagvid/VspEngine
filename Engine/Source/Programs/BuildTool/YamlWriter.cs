using System.Text;
using static Vsp.Shared.YamlScalarFormatter;

namespace Vsp.Shared;

internal static class YamlWriter
{
	private const string Indentation = "  ";

	/// <summary>Writes the document in the contract's block style (two-space indentation).</summary>
	public static string ToYaml(YamlNode root)
	{
		StringBuilder builder = new StringBuilder(512);
		WriteValue(builder, root, 0);
		return builder.ToString();
	}

	private static void WriteValue(StringBuilder builder, YamlNode value, int depth)
	{
		if (value.Kind == YamlKind.Mapping)
		{
			WriteMapping(builder, value, depth);
		}
		else if (value.Kind == YamlKind.Sequence)
		{
			WriteSequence(builder, value, depth);
		}
		else
		{
			builder.Append(FormatScalar(value)).Append('\n');
		}
	}

	private static void WriteMapping(StringBuilder builder, YamlNode mapping, int depth)
	{
		foreach (KeyValuePair<string, YamlNode> member in mapping.Members)
		{
			WriteIndentation(builder, depth);
			builder.Append(FormatScalar(YamlNode.NewString(member.Key))).Append(':');
			WriteMemberValue(builder, member.Value, depth);
		}
	}

	private static void WriteMappingMembers(StringBuilder builder, YamlNode mapping, int depth, bool firstMemberOnCurrentLine)
	{
		for (int memberIndex = 0; memberIndex < mapping.Members.Count; ++memberIndex)
		{
			if (memberIndex > 0 || !firstMemberOnCurrentLine)
			{
				WriteIndentation(builder, depth);
			}

			KeyValuePair<string, YamlNode> member = mapping.Members[memberIndex];
			builder.Append(FormatScalar(YamlNode.NewString(member.Key))).Append(':');
			WriteMemberValue(builder, member.Value, depth);
		}
	}

	private static void WriteMemberValue(StringBuilder builder, YamlNode value, int depth)
	{
		if (value.Kind == YamlKind.Scalar)
		{
			builder.Append(' ').Append(FormatScalar(value)).Append('\n');
			return;
		}

		if (value.Kind == YamlKind.Mapping)
		{
			if (value.MemberCount == 0)
			{
				builder.Append(" {}\n");
				return;
			}
			builder.Append('\n');
			WriteMappingMembers(builder, value, depth + 1, false);
			return;
		}

		if (value.ItemCount == 0)
		{
			builder.Append(" []\n");
			return;
		}
		builder.Append('\n');
		WriteSequence(builder, value, depth + 1);
	}

	private static void WriteSequence(StringBuilder builder, YamlNode sequence, int depth)
	{
		foreach (YamlNode item in sequence.Items)
		{
			WriteIndentation(builder, depth);
			builder.Append('-');

			if (item.Kind == YamlKind.Scalar)
			{
				builder.Append(' ').Append(FormatScalar(item)).Append('\n');
				continue;
			}

			if (item.Kind == YamlKind.Mapping)
			{
				if (item.MemberCount == 0)
				{
					builder.Append(" {}\n");
					continue;
				}
				// A mapping item starts on its dash line; the reader moves the first
				// member to the column the dash put it in.
				builder.Append(' ');
				WriteMappingMembers(builder, item, depth + 1, true);
				continue;
			}

			if (item.ItemCount == 0)
			{
				builder.Append(" []\n");
				continue;
			}
			builder.Append('\n');
			WriteSequence(builder, item, depth + 1);
		}
	}

	private static void WriteIndentation(StringBuilder builder, int depth)
	{
		for (int level = 0; level < depth; ++level)
		{
			builder.Append(Indentation);
		}
	}
}

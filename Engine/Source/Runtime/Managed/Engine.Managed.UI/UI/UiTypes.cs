using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace VspEngine.UI
{
	/// <summary>
	/// A rectangle in UI PIXEL SPACE: the origin is the top-left corner of the
	/// canvas, +X points right and +Y points down, and one unit is one pixel of
	/// the render target.
	///
	/// Pixel space is the coordinate system every layout, every measurement and
	/// every hit test works in; the projection that turns it into clip space is
	/// built once per frame from the engine's NATIVE maths
	/// (<see cref="NativeMath.BuildOrthographicPixelSpace"/>).
	/// </summary>
	public readonly struct UiRect
	{
		public readonly float X;
		public readonly float Y;
		public readonly float Width;
		public readonly float Height;

		public UiRect(float x, float y, float width, float height)
		{
			X = x;
			Y = y;
			Width = width;
			Height = height;
		}

		public float Left => X;
		public float Top => Y;
		public float Right => X + Width;
		public float Bottom => Y + Height;

		public Vector2 Min => new Vector2(X, Y);
		public Vector2 Max => new Vector2(X + Width, Y + Height);
		public Vector2 Center => new Vector2(X + (Width * 0.5f), Y + (Height * 0.5f));

		public bool Contains(Vector2 point) =>
			point.X >= X && point.X < X + Width && point.Y >= Y && point.Y < Y + Height;

		/// <summary>The same rectangle moved by an offset - how a child is placed.</summary>
		public UiRect OffsetBy(Vector2 offset) => new UiRect(X + offset.X, Y + offset.Y, Width, Height);

		/// <summary>The same rectangle with a margin removed from every side.</summary>
		public UiRect Deflate(float margin) =>
			new UiRect(X + margin, Y + margin, MathF.Max(0.0f, Width - (margin * 2.0f)), MathF.Max(0.0f, Height - (margin * 2.0f)));

		public override string ToString() =>
			"UiRect(" + X + ", " + Y + ", " + Width + ", " + Height + ")";
	}

	/// <summary>
	/// One UI vertex. The position is already in CLIP SPACE: a UI layout
	/// transforms its pixel-space corners with the frame's pixel-space
	/// projection on the CPU, so the shader has no matrix to multiply and the
	/// whole interface is one buffer upload.
	///
	/// <c>Uv</c> addresses the texture the draw samples, <c>Color</c> is the
	/// per-vertex colour the fragment stage multiplies by the texture's coverage.
	/// The layout matches the UiVertexInput struct of Assembly/Library/ShaderLibrary/Runtime/UiQuad.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct UiVertex
	{
		public Vector2 Position;
		public Vector2 Uv;
		public Vector4 Color;

		public UiVertex(Vector2 position, Vector2 uv, Vector4 color)
		{
			Position = position;
			Uv = uv;
			Color = color;
		}

		/// <summary>Bytes one vertex occupies in the vertex buffer.</summary>
		public const uint Stride = 32;
	}

	/// <summary>
	/// One draw call of the UI: a run of indices that share a texture. The
	/// draw list merges consecutive quads that sample the same texture, so a
	/// screen full of flat panels and one font costs a handful of draws.
	/// </summary>
	public readonly struct UiDrawCommand
	{
		public readonly int FirstIndex;
		public readonly int IndexCount;
		public readonly int TextureBindlessSlot;

		public UiDrawCommand(int firstIndex, int indexCount, int textureBindlessSlot)
		{
			FirstIndex = firstIndex;
			IndexCount = indexCount;
			TextureBindlessSlot = textureBindlessSlot;
		}
	}

	/// <summary>
	/// The quads one UI frame is made of, in the order they were emitted. A
	/// layout appends rectangles and glyphs; the renderer uploads the vertex and
	/// index arrays once and replays the commands.
	///
	/// The list is reused between frames (the renderer calls
	/// <see cref="Clear"/>), so building a frame allocates nothing once the
	/// buffers have grown to the size the interface needs.
	/// </summary>
	public sealed class UiDrawList
	{
		private readonly List<UiVertex> vertices = new List<UiVertex>(1024);
		private readonly List<uint> indices = new List<uint>(1536);
		private readonly List<UiDrawCommand> commands = new List<UiDrawCommand>(16);

		private readonly Stack<UiRect> m_vClips = new Stack<UiRect>();

		/// <summary>Restricts subsequent geometry to the intersection of nested pixel rectangles.</summary>
		public void PushClip(UiRect pBounds)
		{
			if (m_vClips.TryPeek(out UiRect pParent))
			{
				float fLeft = Math.Max(pBounds.Left, pParent.Left);
				float fTop = Math.Max(pBounds.Top, pParent.Top);
				pBounds = new UiRect(fLeft, fTop, Math.Max(0, Math.Min(pBounds.Right, pParent.Right) - fLeft),
					Math.Max(0, Math.Min(pBounds.Bottom, pParent.Bottom) - fTop));
			}
			m_vClips.Push(pBounds);
		}

		public void PopClip()
		{
			if (m_vClips.Count > 0) m_vClips.Pop();
		}

		/// <summary>Uses the same visible bounds for pointer interaction and geometry.</summary>
		public bool ContainsVisiblePoint(Vector2 vPoint) => !m_vClips.TryPeek(out UiRect pClip) || pClip.Contains(vPoint);

		public IReadOnlyList<UiVertex> Vertices => vertices;
		public IReadOnlyList<uint> Indices => indices;
		public IReadOnlyList<UiDrawCommand> Commands => commands;

		public int QuadCount => vertices.Count / 4;

		/// <summary>Appends an already projected overlay after the frame's ordinary geometry.</summary>
		public void Append(UiDrawList pOverlay)
		{
			uint uVertexOffset = (uint)vertices.Count;
			int iIndexOffset = indices.Count;
			vertices.AddRange(pOverlay.vertices);
			foreach (uint uIndex in pOverlay.indices) indices.Add(uIndex + uVertexOffset);
			foreach (UiDrawCommand pCommand in pOverlay.commands)
				commands.Add(new UiDrawCommand(pCommand.FirstIndex + iIndexOffset, pCommand.IndexCount, pCommand.TextureBindlessSlot));
		}

		public void Clear()
		{
			m_vClips.Clear();
			vertices.Clear();
			indices.Clear();
			commands.Clear();
		}

		/// <summary>
		/// Appends one quad. <paramref name="min"/> and <paramref name="max"/> are
		/// the corners in PIXEL space; <paramref name="projection"/> carries them
		/// into clip space. The four corners keep the colours given so a quad can
		/// carry a gradient without a second draw.
		/// </summary>
		public void AddQuad(
			Vector2 min,
			Vector2 max,
			Vector2 uvMin,
			Vector2 uvMax,
			Vector4 topLeftColor,
			Vector4 topRightColor,
			Vector4 bottomRightColor,
			Vector4 bottomLeftColor,
			int textureBindlessSlot,
			Matrix4x4 projection)
		{
			if (max.X <= min.X || max.Y <= min.Y) return;
			if (m_vClips.TryPeek(out UiRect pClip))
			{
				Vector2 vMin = Vector2.Max(min, pClip.Min);
				Vector2 vMax = Vector2.Min(max, pClip.Max);
				if (vMax.X <= vMin.X || vMax.Y <= vMin.Y) return;
				Vector2 vStart = (vMin - min) / (max - min);
				Vector2 vEnd = (vMax - min) / (max - min);
				Vector2 vUvRange = uvMax - uvMin;
				uvMax = uvMin + vUvRange * vEnd;
				uvMin += vUvRange * vStart;
				Vector4 vTopLeft = Vector4.Lerp(topLeftColor, topRightColor, vStart.X);
				Vector4 vTopRight = Vector4.Lerp(topLeftColor, topRightColor, vEnd.X);
				Vector4 vBottomLeft = Vector4.Lerp(bottomLeftColor, bottomRightColor, vStart.X);
				Vector4 vBottomRight = Vector4.Lerp(bottomLeftColor, bottomRightColor, vEnd.X);
				topLeftColor = Vector4.Lerp(vTopLeft, vBottomLeft, vStart.Y);
				topRightColor = Vector4.Lerp(vTopRight, vBottomRight, vStart.Y);
				bottomLeftColor = Vector4.Lerp(vTopLeft, vBottomLeft, vEnd.Y);
				bottomRightColor = Vector4.Lerp(vTopRight, vBottomRight, vEnd.Y);
				min = vMin;
				max = vMax;
			}
			int firstIndex = indices.Count;

			AppendDrawCommand(firstIndex, 6, textureBindlessSlot);

			uint baseVertex = (uint)vertices.Count;
			vertices.Add(new UiVertex(Project(min.X, min.Y, projection), new Vector2(uvMin.X, uvMin.Y), topLeftColor));
			vertices.Add(new UiVertex(Project(max.X, min.Y, projection), new Vector2(uvMax.X, uvMin.Y), topRightColor));
			vertices.Add(new UiVertex(Project(max.X, max.Y, projection), new Vector2(uvMax.X, uvMax.Y), bottomRightColor));
			vertices.Add(new UiVertex(Project(min.X, max.Y, projection), new Vector2(uvMin.X, uvMax.Y), bottomLeftColor));

			// Two triangles, wound so the quad is visible from either side: the
			// UI pipeline culls nothing, which keeps a mirrored layout working.
			indices.Add(baseVertex + 0);
			indices.Add(baseVertex + 1);
			indices.Add(baseVertex + 2);
			indices.Add(baseVertex + 0);
			indices.Add(baseVertex + 2);
			indices.Add(baseVertex + 3);
		}

		/// <summary>Appends a flat-coloured quad - a panel, a bar, a border.</summary>
		public void AddRectangle(UiRect rectangle, Vector4 color, int textureBindlessSlot, Matrix4x4 projection)
		{
			AddQuad(rectangle.Min, rectangle.Max, Vector2.Zero, Vector2.One, color, color, color, color, textureBindlessSlot, projection);
		}

		/// <summary>Appends a solid-coloured triangle, clipped to the active clip stack while keeping 4-vertex stride alignment.</summary>
		public void AddTriangle(Vector2 p0, Vector2 p1, Vector2 p2, Vector4 color, int textureBindlessSlot, Matrix4x4 projection)
		{
			ReadOnlySpan<Vector2> vPoints = stackalloc Vector2[] { p0, p1, p2 };
			AddPolygon(vPoints, color, textureBindlessSlot, projection);
		}

		/// <summary>Appends a solid-coloured convex polygon, clipped to the active clip stack.</summary>
		public void AddPolygon(ReadOnlySpan<Vector2> points, Vector4 color, int textureBindlessSlot, Matrix4x4 projection)
		{
			if (points.Length < 3 || points.Length > 24) return;

			Span<Vector2> vBufferA = stackalloc Vector2[32];
			Span<Vector2> vBufferB = stackalloc Vector2[32];
			int iCount = points.Length;
			for (int iIndex = 0; iIndex < iCount; ++iIndex)
			{
				vBufferA[iIndex] = points[iIndex];
			}

			if (m_vClips.TryPeek(out UiRect pClip))
			{
				if (pClip.Width <= 0.0f || pClip.Height <= 0.0f) return;
				iCount = ClipAgainstEdge(vBufferA, iCount, vBufferB, 0, pClip.Left);
				if (iCount < 3) return;
				iCount = ClipAgainstEdge(vBufferB, iCount, vBufferA, 1, pClip.Right);
				if (iCount < 3) return;
				iCount = ClipAgainstEdge(vBufferA, iCount, vBufferB, 2, pClip.Top);
				if (iCount < 3) return;
				iCount = ClipAgainstEdge(vBufferB, iCount, vBufferA, 3, pClip.Bottom);
				if (iCount < 3) return;
			}

			if (iCount == 4)
			{
				AppendDrawCommand(indices.Count, 6, textureBindlessSlot);
				uint uBaseVertex = (uint)vertices.Count;
				Vector2 vUv = new Vector2(0.5f, 0.5f);
				vertices.Add(new UiVertex(Project(vBufferA[0].X, vBufferA[0].Y, projection), vUv, color));
				vertices.Add(new UiVertex(Project(vBufferA[1].X, vBufferA[1].Y, projection), vUv, color));
				vertices.Add(new UiVertex(Project(vBufferA[2].X, vBufferA[2].Y, projection), vUv, color));
				vertices.Add(new UiVertex(Project(vBufferA[3].X, vBufferA[3].Y, projection), vUv, color));
				indices.Add(uBaseVertex + 0);
				indices.Add(uBaseVertex + 1);
				indices.Add(uBaseVertex + 2);
				indices.Add(uBaseVertex + 0);
				indices.Add(uBaseVertex + 2);
				indices.Add(uBaseVertex + 3);
				return;
			}

			Vector2 vFanAnchor = vBufferA[0];
			Vector2 vSolidUv = new Vector2(0.5f, 0.5f);
			for (int iTriangle = 1; iTriangle < iCount - 1; ++iTriangle)
			{
				AppendDrawCommand(indices.Count, 3, textureBindlessSlot);
				uint uBaseVertex = (uint)vertices.Count;
				Vector2 v1 = vBufferA[iTriangle];
				Vector2 v2 = vBufferA[iTriangle + 1];
				// Keep vertices aligned on 4-vertex boundaries so QuadCount strides stay consistent.
				vertices.Add(new UiVertex(Project(vFanAnchor.X, vFanAnchor.Y, projection), vSolidUv, color));
				vertices.Add(new UiVertex(Project(v1.X, v1.Y, projection), vSolidUv, color));
				vertices.Add(new UiVertex(Project(v2.X, v2.Y, projection), vSolidUv, color));
				vertices.Add(new UiVertex(Project(v2.X, v2.Y, projection), vSolidUv, color));
				indices.Add(uBaseVertex + 0);
				indices.Add(uBaseVertex + 1);
				indices.Add(uBaseVertex + 2);
			}
		}

		private void AppendDrawCommand(int iFirstIndex, int iIndexCount, int iTextureBindlessSlot)
		{
			if (commands.Count > 0)
			{
				UiDrawCommand pLastCommand = commands[commands.Count - 1];
				if (pLastCommand.TextureBindlessSlot == iTextureBindlessSlot &&
					pLastCommand.FirstIndex + pLastCommand.IndexCount == iFirstIndex)
				{
					commands[commands.Count - 1] = new UiDrawCommand(
						pLastCommand.FirstIndex, pLastCommand.IndexCount + iIndexCount, iTextureBindlessSlot);
					return;
				}
			}
			commands.Add(new UiDrawCommand(iFirstIndex, iIndexCount, iTextureBindlessSlot));
		}

		private static int ClipAgainstEdge(ReadOnlySpan<Vector2> vInput, int iInputCount, Span<Vector2> vOutput, int iEdge, float fBound)
		{
			int iOutCount = 0;
			if (iInputCount <= 0) return 0;
			Vector2 vPrev = vInput[iInputCount - 1];
			bool bPrevInside = IsInsideClipEdge(vPrev, iEdge, fBound);

			for (int iIndex = 0; iIndex < iInputCount; ++iIndex)
			{
				Vector2 vCurr = vInput[iIndex];
				bool bCurrInside = IsInsideClipEdge(vCurr, iEdge, fBound);
				if (bCurrInside)
				{
					if (!bPrevInside && iOutCount < vOutput.Length)
					{
						vOutput[iOutCount++] = IntersectClipEdge(vPrev, vCurr, iEdge, fBound);
					}
					if (iOutCount < vOutput.Length)
					{
						vOutput[iOutCount++] = vCurr;
					}
				}
				else if (bPrevInside && iOutCount < vOutput.Length)
				{
					vOutput[iOutCount++] = IntersectClipEdge(vPrev, vCurr, iEdge, fBound);
				}
				vPrev = vCurr;
				bPrevInside = bCurrInside;
			}
			return iOutCount;
		}

		private static bool IsInsideClipEdge(Vector2 vPoint, int iEdge, float fBound) => iEdge switch
		{
			0 => vPoint.X >= fBound,
			1 => vPoint.X <= fBound,
			2 => vPoint.Y >= fBound,
			_ => vPoint.Y <= fBound,
		};

		private static Vector2 IntersectClipEdge(Vector2 vStart, Vector2 vEnd, int iEdge, float fBound)
		{
			Vector2 vDelta = vEnd - vStart;
			if (iEdge is 0 or 1)
			{
				float fT = MathF.Abs(vDelta.X) > 1e-6f ? (fBound - vStart.X) / vDelta.X : 0.0f;
				return new Vector2(fBound, vStart.Y + vDelta.Y * fT);
			}
			float fTy = MathF.Abs(vDelta.Y) > 1e-6f ? (fBound - vStart.Y) / vDelta.Y : 0.0f;
			return new Vector2(vStart.X + vDelta.X * fTy, fBound);
		}

		/// <summary>
		/// Appends a run of glyph quads. <paramref name="glyphQuads"/> is the
		/// native layout (8 floats per glyph: left, top, right, bottom, u0, v0,
		/// u1, v1) and <paramref name="origin"/> is where the text's top-left
		/// corner sits in pixel space.
		/// </summary>
		public void AddGlyphs(
			ReadOnlySpan<float> glyphQuads,
			Vector2 origin,
			Vector4 color,
			int textureBindlessSlot,
			Matrix4x4 projection)
		{
			const int QuadFloatCount = 8;
			int quadCount = glyphQuads.Length / QuadFloatCount;
			for (int quadIndex = 0; quadIndex < quadCount; ++quadIndex)
			{
				int offset = quadIndex * QuadFloatCount;
				float left = MathF.Round(glyphQuads[offset + 0] + origin.X);
				float top = MathF.Round(glyphQuads[offset + 1] + origin.Y);
				float right = left + MathF.Round(glyphQuads[offset + 2] - glyphQuads[offset]);
				float bottom = top + MathF.Round(glyphQuads[offset + 3] - glyphQuads[offset + 1]);

				// A space carries an empty rectangle on purpose; skipping it here
				// keeps the vertex buffer free of degenerate quads.
				if (right <= left || bottom <= top)
				{
					continue;
				}

				AddQuad(
					new Vector2(left, top),
					new Vector2(right, bottom),
					new Vector2(glyphQuads[offset + 4], glyphQuads[offset + 5]),
					new Vector2(glyphQuads[offset + 6], glyphQuads[offset + 7]),
					color, color, color, color,
					textureBindlessSlot,
					projection);
			}
		}

		/// <summary>
		/// A pixel-space position taken through the frame's pixel-space
		/// projection, i.e. into the clip space the vertex buffer stores.
		///
		/// <see cref="Matrix4x4"/> transforms a COLUMN vector (result = M * v), so
		/// the first row - M11, M12, M14 - produces the x and the second row the y.
		/// The translation of the pixel-space projection lives in the fourth
		/// COLUMN (M14 = M24 = -1), which is what puts the top-left pixel at the
		/// clip-space corner instead of at the centre.
		/// </summary>
		private static Vector2 Project(float x, float y, Matrix4x4 projection)
		{
			return new Vector2(
				(x * projection.M11) + (y * projection.M12) + projection.M14,
				(x * projection.M21) + (y * projection.M22) + projection.M24);
		}
	}

	/// <summary>
	/// The pointer state a UI frame reacts to, gathered from
	/// <see cref="Input"/> by the canvas so an element never talks to the input
	/// system itself.
	/// </summary>
	public readonly struct UiInputState
	{
		/// <summary>Pointer position in UI pixel space.</summary>
		public readonly Vector2 MousePosition;

		/// <summary>True while the primary button is held.</summary>
		public readonly bool IsMouseButtonDown;

		/// <summary>True only on the frame the primary button went down.</summary>
		public readonly bool WasMouseButtonPressed;
		public readonly bool WasRightMouseButtonPressed;

		/// <summary>True only on the frame the primary button was released.</summary>
		public readonly bool WasMouseButtonReleased;

		/// <summary>Characters typed this frame, in order; empty when none were.</summary>
		public readonly string TypedText;

		/// <summary>True only on the frame backspace went down - how a text field deletes.</summary>
		public readonly bool WasBackspacePressed;

		/// <summary>True only on the frame enter went down - how a text field submits.</summary>
		public readonly bool WasEnterPressed;

		/// <summary>
		/// How far the wheel turned this frame, in steps: positive is "away from the
		/// user". It is what a list box scrolls with and what a viewport zooms with,
		/// and it is CAPTURED here like the rest of the frame's input so two controls
		/// cannot each read a different part of one gesture.
		/// </summary>
		public readonly Vector2 ScrollDelta;

		public UiInputState(
			Vector2 mousePosition,
			bool isMouseButtonDown,
			bool wasMouseButtonPressed,
			bool wasMouseButtonReleased,
			string typedText,
			bool wasBackspacePressed,
			bool wasEnterPressed,
			Vector2 scrollDelta = default,
			bool wasRightMouseButtonPressed = false)
		{
			MousePosition = mousePosition;
			IsMouseButtonDown = isMouseButtonDown;
			WasMouseButtonPressed = wasMouseButtonPressed;
			WasMouseButtonReleased = wasMouseButtonReleased;
			TypedText = typedText;
			WasBackspacePressed = wasBackspacePressed;
			WasEnterPressed = wasEnterPressed;
			ScrollDelta = scrollDelta;
			WasRightMouseButtonPressed = wasRightMouseButtonPressed;
		}

		/// <summary>
		/// Reads one frame's input from the engine's facade. It is called EXACTLY
		/// ONCE per frame (by <see cref="UiSystem"/>), because the typed text is
		/// DRAINED here: a widget that captured its own state would leave the next
		/// one with nothing. Every widget gets the same captured state.
		/// </summary>
		public static UiInputState Capture()
		{
			return new UiInputState(
				Input.MousePosition,
				Input.GetMouseButton(0),
				Input.GetMouseButtonDown(0),
				Input.GetMouseButtonUp(0),
				Input.ReadTypedText(),
				Input.GetKeyDown(KeyCode.Backspace),
				Input.GetKeyDown(KeyCode.Enter),
				Input.MouseScroll, Input.GetMouseButtonDown(1));
		}
	}
}

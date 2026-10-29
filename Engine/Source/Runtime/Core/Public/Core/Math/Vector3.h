#pragma once

#include <cmath>
#include <type_traits>

#include "Core/Core.h"
#include "Core/Math/Simd.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Vector3
	// -------------------------------------------------------------------------
	// Three-component float vector (x, y, z), the engine's point/direction type.
	//
	// Right-handed, Y up: an object's forward is its local -Z, its up is +Y and
	// its right is +X, which is the convention Transform and Camera use.
	//
	// THE ARITHMETIC RUNS ON FOUR SIMD LANES when the build has them (Math/Simd.h
	// decides; the C++ operator form is the fallback). A Vector3 is 12 bytes, so a
	// kernel may NOT read the object itself - that would read past it - and the
	// two operands are copied into a padded four-lane local first. The ARITHMETIC
	// is still vectorized; only the load is not.
	//
	// The operators stay CONSTEXPR: a SIMD intrinsic is not a constant expression,
	// so the paths are selected with std::is_constant_evaluated and a constant
	// expression takes the operator form. Both produce the same value.
	//
	// The component-wise helpers that are shapes rather than arithmetic (Cross,
	// Min, Max, Lerp, Scale) stay written out, because a shuffle is not clearer
	// than the three terms it would replace.
	//
	// Nothing here throws and nothing allocates.
	// -------------------------------------------------------------------------
	struct Vector3
	{
		float fX = 0.0f;
		float fY = 0.0f;
		float fZ = 0.0f;

		// -------- Ready-made values --------
		// Declared here and defined after the class, because a static data member
		// of an incomplete type cannot be initialised inside its own definition.
		static const Vector3 Zero;
		static const Vector3 One;
		static const Vector3 UnitX;
		static const Vector3 UnitY;
		static const Vector3 UnitZ;
		static const Vector3 Forward;
		static const Vector3 Up;
		static const Vector3 Right;

		// -------- Construction --------
		constexpr Vector3() = default;
		constexpr Vector3(float fInX, float fInY, float fInZ)
			: fX(fInX)
			, fY(fInY)
			, fZ(fInZ)
		{
		}

		explicit constexpr Vector3(float fScalar)
			: fX(fScalar)
			, fY(fScalar)
			, fZ(fScalar)
		{
		}

		// -------- Component access --------
		constexpr float operator[](size_t nComponentIndex) const
		{
			return (nComponentIndex == 0) ? fX : ((nComponentIndex == 1) ? fY : fZ);
		}

		constexpr float& operator[](size_t nComponentIndex)
		{
			return (nComponentIndex == 0) ? fX : ((nComponentIndex == 1) ? fY : fZ);
		}

		// -------- Arithmetic --------
		constexpr Vector3 operator+(const Vector3& Other) const
		{
			if (!std::is_constant_evaluated())
			{
				float aLeft[4] = {};
				float aRight[4] = {};
				float aResult[4] = {};
				StorePaddedLanes(aLeft);
				Other.StorePaddedLanes(aRight);
				SimdAdd4(aLeft, aRight, aResult);
				return FromPaddedLanes(aResult);
			}
			return Vector3(fX + Other.fX, fY + Other.fY, fZ + Other.fZ);
		}

		constexpr Vector3 operator-(const Vector3& Other) const
		{
			if (!std::is_constant_evaluated())
			{
				float aLeft[4] = {};
				float aRight[4] = {};
				float aResult[4] = {};
				StorePaddedLanes(aLeft);
				Other.StorePaddedLanes(aRight);
				SimdSubtract4(aLeft, aRight, aResult);
				return FromPaddedLanes(aResult);
			}
			return Vector3(fX - Other.fX, fY - Other.fY, fZ - Other.fZ);
		}

		constexpr Vector3 operator*(float fScalar) const
		{
			if (!std::is_constant_evaluated())
			{
				float aLeft[4] = {};
				float aResult[4] = {};
				StorePaddedLanes(aLeft);
				SimdScale4(aLeft, fScalar, aResult);
				return FromPaddedLanes(aResult);
			}
			return Vector3(fX * fScalar, fY * fScalar, fZ * fScalar);
		}

		constexpr Vector3 operator/(float fScalar) const
		{
			if (!std::is_constant_evaluated())
			{
				float aLeft[4] = {};
				float aResult[4] = {};
				StorePaddedLanes(aLeft);
				SimdDivide4(aLeft, fScalar, aResult);
				return FromPaddedLanes(aResult);
			}
			return Vector3(fX / fScalar, fY / fScalar, fZ / fScalar);
		}

		constexpr Vector3 operator-() const
		{
			if (!std::is_constant_evaluated())
			{
				float aLeft[4] = {};
				float aResult[4] = {};
				StorePaddedLanes(aLeft);
				SimdNegate4(aLeft, aResult);
				return FromPaddedLanes(aResult);
			}
			return Vector3(-fX, -fY, -fZ);
		}

		// The in-place operators stay scalar: they are a few stores either way, and
		// a reader can see exactly what they change.
		constexpr Vector3& operator+=(const Vector3& Other) { fX += Other.fX; fY += Other.fY; fZ += Other.fZ; return *this; }
		constexpr Vector3& operator-=(const Vector3& Other) { fX -= Other.fX; fY -= Other.fY; fZ -= Other.fZ; return *this; }
		constexpr Vector3& operator*=(float fScalar) { fX *= fScalar; fY *= fScalar; fZ *= fScalar; return *this; }
		constexpr Vector3& operator/=(float fScalar) { fX /= fScalar; fY /= fScalar; fZ /= fScalar; return *this; }

		constexpr bool operator==(const Vector3& Other) const { return fX == Other.fX && fY == Other.fY && fZ == Other.fZ; }
		constexpr bool operator!=(const Vector3& Other) const { return !(*this == Other); }

		// -------- Measurement --------
		// These are not constexpr, so they take the SIMD path directly. The fourth
		// lane is a zero, which leaves the left-to-right sum the operator form
		// writes unchanged.
		float GetLengthSquared() const
		{
			float aLeft[4] = {};
			float aProducts[4] = {};
			StorePaddedLanes(aLeft);
			SimdMultiply4(aLeft, aLeft, aProducts);
			return SimdHorizontalSum4InLaneOrder(aProducts);
		}

		float GetLength() const { return std::sqrt(GetLengthSquared()); }

		// Unit vector in the same direction; a zero-length vector stays zero.
		Vector3 GetNormalized() const
		{
			const float fLengthSquared = GetLengthSquared();
			if (fLengthSquared <= 0.0f)
			{
				return Zero;
			}
			return *this / std::sqrt(fLengthSquared);
		}

		// Normalizes in place and reports the length it had.
		float Normalize()
		{
			const float fLength = GetLength();
			if (fLength > 0.0f)
			{
				fX /= fLength;
				fY /= fLength;
				fZ /= fLength;
			}
			return fLength;
		}

		float Dot(const Vector3& Other) const
		{
			float aLeft[4] = {};
			float aRight[4] = {};
			float aProducts[4] = {};
			StorePaddedLanes(aLeft);
			Other.StorePaddedLanes(aRight);
			SimdMultiply4(aLeft, aRight, aProducts);
			return SimdHorizontalSum4InLaneOrder(aProducts);
		}

		float DistanceTo(const Vector3& Other) const { return (*this - Other).GetLength(); }
		float DistanceSquaredTo(const Vector3& Other) const { return (*this - Other).GetLengthSquared(); }

		// -------- Helpers --------
		static constexpr Vector3 Cross(const Vector3& Left, const Vector3& Right)
		{
			return Vector3(
				(Left.fY * Right.fZ) - (Left.fZ * Right.fY),
				(Left.fZ * Right.fX) - (Left.fX * Right.fZ),
				(Left.fX * Right.fY) - (Left.fY * Right.fX));
		}

		static constexpr float Dot(const Vector3& Left, const Vector3& Right)
		{
			return (Left.fX * Right.fX) + (Left.fY * Right.fY) + (Left.fZ * Right.fZ);
		}

		static constexpr Vector3 Lerp(const Vector3& From, const Vector3& To, float fFactor)
		{
			return Vector3(
				From.fX + ((To.fX - From.fX) * fFactor),
				From.fY + ((To.fY - From.fY) * fFactor),
				From.fZ + ((To.fZ - From.fZ) * fFactor));
		}

		static constexpr Vector3 Min(const Vector3& Left, const Vector3& Right)
		{
			return Vector3(
				Left.fX < Right.fX ? Left.fX : Right.fX,
				Left.fY < Right.fY ? Left.fY : Right.fY,
				Left.fZ < Right.fZ ? Left.fZ : Right.fZ);
		}

		static constexpr Vector3 Max(const Vector3& Left, const Vector3& Right)
		{
			return Vector3(
				Left.fX > Right.fX ? Left.fX : Right.fX,
				Left.fY > Right.fY ? Left.fY : Right.fY,
				Left.fZ > Right.fZ ? Left.fZ : Right.fZ);
		}

		// Component-wise product.
		static constexpr Vector3 Scale(const Vector3& Left, const Vector3& Right)
		{
			return Vector3(Left.fX * Right.fX, Left.fY * Right.fY, Left.fZ * Right.fZ);
		}

		// The vector a spherical direction points along: yaw turns about +Y,
		// pitch rises above the horizon. Both angles are in radians, and yaw 0
		// looks down -Z (the engine's forward).
		static Vector3 FromSpherical(float fYawRadians, float fPitchRadians)
		{
			const float fCosPitch = std::cos(fPitchRadians);
			return Vector3(
				std::sin(fYawRadians) * fCosPitch,
				std::sin(fPitchRadians),
				-std::cos(fYawRadians) * fCosPitch);
		}

	private:
		// Writes x, y, z and a zero for the fourth lane. The zero is what makes a
		// padded dot product equal the three-term one.
		constexpr void StorePaddedLanes(float* pLanes) const
		{
			pLanes[0] = fX;
			pLanes[1] = fY;
			pLanes[2] = fZ;
			pLanes[3] = 0.0f;
		}

		static constexpr Vector3 FromPaddedLanes(const float* pLanes)
		{
			return Vector3(pLanes[0], pLanes[1], pLanes[2]);
		}
	};

	inline constexpr Vector3 operator*(float fScalar, const Vector3& Value)
	{
		return Vector3(Value.fX * fScalar, Value.fY * fScalar, Value.fZ * fScalar);
	}

	inline constexpr Vector3 Vector3::Zero{ 0.0f, 0.0f, 0.0f };
	inline constexpr Vector3 Vector3::One{ 1.0f, 1.0f, 1.0f };
	inline constexpr Vector3 Vector3::UnitX{ 1.0f, 0.0f, 0.0f };
	inline constexpr Vector3 Vector3::UnitY{ 0.0f, 1.0f, 0.0f };
	inline constexpr Vector3 Vector3::UnitZ{ 0.0f, 0.0f, 1.0f };
	inline constexpr Vector3 Vector3::Forward{ 0.0f, 0.0f, -1.0f };
	inline constexpr Vector3 Vector3::Up{ 0.0f, 1.0f, 0.0f };
	inline constexpr Vector3 Vector3::Right{ 1.0f, 0.0f, 0.0f };
}

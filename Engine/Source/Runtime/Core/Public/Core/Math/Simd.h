#pragma once

#include "Core/Core.h"

// ---------------------------------------------------------------------------
// Simd
// ---------------------------------------------------------------------------
// The engine's SIMD capability, and the four-lane float kernels the math types
// are built on.
//
// CAPABILITY. On x86/x64 SSE2 is part of the baseline (it is required by x64 and
// is the default for x86), so the kernels below compile to SSE. Everywhere else -
// and on a build that defines VSP_NO_SIMD - the same functions are plain C++
// loops, which is exactly the fallback the math types are also written in. The
// two paths compute IDENTICAL values: every kernel is ELEMENTWISE, and a dot
// product's lanes are summed in the same left-to-right order the scalar
// expression uses, so neither changes a result - only the instructions that
// produce it.
//
// WHY float[4] AND NOT __m128 IN A SIGNATURE. A kernel takes and returns plain
// floats so that the headers using it stay portable, so a reader does not have to
// know which instruction set is in play, and so the scalar fallback is a drop-in
// replacement with no #if at the call site.
//
// THE 16-BYTE LOAD RULE. A kernel reads four floats from an input pointer. Only a
// type that is AT LEAST 16 BYTES may pass the address of its own first member -
// Vector4 may, Vector3 (12 bytes) and Vector2 (8 bytes) may NOT, because that
// would read past the object. Those two copy into a padded local first; the
// arithmetic is still vectorized, the load simply is not.
// ---------------------------------------------------------------------------

#if !defined(VSP_NO_SIMD)
	#if defined(_MSC_VER) && (defined(_M_X64) || defined(_M_IX86))
		#define VSP_SIMD_SSE2 1
	#elif defined(__SSE2__) || defined(__x86_64__)
		#define VSP_SIMD_SSE2 1
	#endif
#endif

#if defined(VSP_SIMD_SSE2)
	#include <emmintrin.h>
#endif

namespace Vsp
{
	// True when this build compiled the SSE2 kernels in; false when it fell back
	// to the C++ operator form.
	constexpr bool IsSimdAvailable()
	{
#if defined(VSP_SIMD_SSE2)
		return true;
#else
		return false;
#endif
	}

	// -------- Elementwise kernels --------

	inline void SimdAdd4(const float* pLeft, const float* pRight, float* pOut)
	{
#if defined(VSP_SIMD_SSE2)
		_mm_storeu_ps(pOut, _mm_add_ps(_mm_loadu_ps(pLeft), _mm_loadu_ps(pRight)));
#else
		for (int nLane = 0; nLane < 4; ++nLane)
		{
			pOut[nLane] = pLeft[nLane] + pRight[nLane];
		}
#endif
	}

	inline void SimdSubtract4(const float* pLeft, const float* pRight, float* pOut)
	{
#if defined(VSP_SIMD_SSE2)
		_mm_storeu_ps(pOut, _mm_sub_ps(_mm_loadu_ps(pLeft), _mm_loadu_ps(pRight)));
#else
		for (int nLane = 0; nLane < 4; ++nLane)
		{
			pOut[nLane] = pLeft[nLane] - pRight[nLane];
		}
#endif
	}

	// The four LANE PRODUCTS of a dot product; the caller sums them. It is the
	// same operation as a component-wise product, named for the use that matters.
	inline void SimdMultiply4(const float* pLeft, const float* pRight, float* pOut)
	{
#if defined(VSP_SIMD_SSE2)
		_mm_storeu_ps(pOut, _mm_mul_ps(_mm_loadu_ps(pLeft), _mm_loadu_ps(pRight)));
#else
		for (int nLane = 0; nLane < 4; ++nLane)
		{
			pOut[nLane] = pLeft[nLane] * pRight[nLane];
		}
#endif
	}

	inline void SimdScale4(const float* pValues, float fScalar, float* pOut)
	{
#if defined(VSP_SIMD_SSE2)
		_mm_storeu_ps(pOut, _mm_mul_ps(_mm_loadu_ps(pValues), _mm_set1_ps(fScalar)));
#else
		for (int nLane = 0; nLane < 4; ++nLane)
		{
			pOut[nLane] = pValues[nLane] * fScalar;
		}
#endif
	}

	inline void SimdDivide4(const float* pValues, float fDivisor, float* pOut)
	{
#if defined(VSP_SIMD_SSE2)
		_mm_storeu_ps(pOut, _mm_div_ps(_mm_loadu_ps(pValues), _mm_set1_ps(fDivisor)));
#else
		for (int nLane = 0; nLane < 4; ++nLane)
		{
			pOut[nLane] = pValues[nLane] / fDivisor;
		}
#endif
	}

	inline void SimdNegate4(const float* pValues, float* pOut)
	{
#if defined(VSP_SIMD_SSE2)
		const __m128 fSignMask = _mm_set1_ps(-0.0f);
		_mm_storeu_ps(pOut, _mm_xor_ps(_mm_loadu_ps(pValues), fSignMask));
#else
		for (int nLane = 0; nLane < 4; ++nLane)
		{
			pOut[nLane] = -pValues[nLane];
		}
#endif
	}

	// Adds four lane products LEFT TO RIGHT - the order the scalar expressions in
	// this library are written in, which is what keeps a dot product or a matrix
	// element bit-for-bit what it was. (The scalar form starts its sum at 0.0f;
	// that can only differ in the SIGN of a zero result, never in its value.)
	inline float SimdHorizontalSum4InLaneOrder(const float* pLanes)
	{
		return ((pLanes[0] + pLanes[1]) + pLanes[2]) + pLanes[3];
	}
}

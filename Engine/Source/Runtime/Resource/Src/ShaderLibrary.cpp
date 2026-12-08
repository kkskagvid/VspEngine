#include "Core/RuntimePCH.h"

#include <cstdio>
#include <cstring>
#include <vector>

#include "Resource/Scene/Scene.h"
#include "Core/FileSystem.h"
#include "Core/PlatformMisc.h"
#include "Core/VspPathBuilder.h"
#include "Resource/VspPaths.h"
#include "Core/EngineServices.h"
#include "Core/Json/JsonReader.h"
#include "Core/Logging/Log.h"
#include "Core/String/StringFormat.h"
#include "Core/VsfoFormat.h"
#include "RHI/ShaderBindings.h"
#include "Resource/Scene/ShaderContainer.h"
#include "Resource/ShaderLibrary.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "ShaderLibrary";

	// -------------------------------------------------------------------------
	// Binding check
	// -------------------------------------------------------------------------
	// The engine owns the descriptor set (see Graphics/ShaderBindings.h): each
	// resource the engine provides has exactly one binding, and HLSLCC numbers a
	// shader's resources to match. A shader that asks for a binding the engine
	// does not provide cannot be drawn with, so it is rejected here, by name,
	// instead of failing later inside the driver.
	// -------------------------------------------------------------------------
	static bool ValidateStageBindings(
		const String& sShaderName,
		const char* pStageName,
		const Shader::StageModule& stage,
		String& outErrorText)
	{
		char sMessage[512] = {};

		for (uint32 uResourceIndex = 0; uResourceIndex < stage.uResourceCount; ++uResourceIndex)
		{
			const Shader::ResourceBinding& resource = stage.Resources[uResourceIndex];

			uint32 uExpectedSet = ShaderBindings::k_nDescriptorSet;
			uint32 uExpectedBinding = 0;
			switch (resource.eKind)
			{
			case ShaderResourceKind::UniformBuffer:
				// A uniform block is one of the engine's fixed-name blocks - the
				// camera at binding 0 (CONSTANT_BUFFER(PerCamera)), the per-draw
				// block at 1 (PreDraw), the material at 4, and the frame's globals,
				// lighting and shadow at 5, 6 and 7 - or a block of the PASS'S OWN
				// in the pool at 8..15. HLSLCC puts each where its NAME (or its
				// slot) says it belongs, and a block at any OTHER binding is one the
				// engine never binds.
				if (resource.uDescriptorSet != ShaderBindings::k_nDescriptorSet ||
					(!ShaderBindings::IsUniformBlockBinding(resource.uBinding) &&
						!ShaderBindings::IsUserBlockSlot(resource.uBinding)))
				{
					snprintf(sMessage, sizeof(sMessage),
						"the shader '%s' reads the uniform block '%s' in its %s stage at set %u binding %u, "
						"but the engine binds a fixed block at %u, %u, %u, %u, %u and %u, and a block of the "
						"pass's own at %u..%u",
						sShaderName.GetData(), resource.Name, pStageName,
						resource.uDescriptorSet, resource.uBinding,
						ShaderBindings::k_nCameraUniformBuffer, ShaderBindings::k_nDrawConstantBuffer,
						ShaderBindings::k_nPerMaterialUniformBuffer, ShaderBindings::k_nPerFrameUniformBuffer,
						ShaderBindings::k_nLightingUniformBuffer, ShaderBindings::k_nShadowUniformBuffer,
						ShaderBindings::k_nUserBlockBindingBase, ShaderBindings::k_nMaxBindingSlotCount - 1u);
					outErrorText = sMessage;
					return false;
				}
				continue;

			case ShaderResourceKind::SampledImage:
				// The bindless texture array is the ONLY binding of its OWN set: a
				// variable-count binding has to be the last binding of the set that
				// declares it, so the array cannot sit among the engine's bindings.
				uExpectedSet = ShaderBindings::k_nBindlessDescriptorSet;
				uExpectedBinding = ShaderBindings::k_nBindlessTextures;
				break;

			case ShaderResourceKind::Sampler:
				uExpectedBinding = ShaderBindings::k_nBindlessSampler;
				break;

			default:
				snprintf(sMessage, sizeof(sMessage),
					"the shader '%s' reads '%s' (%s) in its %s stage, which the engine cannot provide",
					sShaderName.GetData(), resource.Name, ToShaderResourceKindName(resource.eKind), pStageName);
				outErrorText = sMessage;
				return false;
			}

			if (resource.uDescriptorSet != uExpectedSet || resource.uBinding != uExpectedBinding)
			{
				snprintf(sMessage, sizeof(sMessage),
					"the shader '%s' reads '%s' (%s) in its %s stage at set %u binding %u, "
					"but the engine provides it at set %u binding %u",
					sShaderName.GetData(), resource.Name, ToShaderResourceKindName(resource.eKind), pStageName,
					resource.uDescriptorSet, resource.uBinding,
					uExpectedSet, uExpectedBinding);
				outErrorText = sMessage;
				return false;
			}
		}

		// ---- The blocks themselves ----
		// Every uniform block a stage declares has to fit the ONE range the engine
		// binds a block with, because the camera block and the per-draw block of
		// every pipeline share it.
		for (uint32 uBlockIndex = 0; uBlockIndex < stage.uConstantBufferCount; ++uBlockIndex)
		{
			const Shader::ConstantBufferBinding& block = stage.ConstantBuffers[uBlockIndex];

			// A block at one of the engine's FIXED bindings has to be the block
			// whose NAME belongs there: a shader whose camera block sits where the
			// per-draw block belongs would read the draw's data as the camera's. The
			// name is the contract, so the name is what is checked - which also
			// catches a container compiled against an older vocabulary.
			//
			// A block in the POOL is the PASS'S OWN, so its name is the pass's to
			// choose and there is nothing to compare it with: it is bound by slot,
			// which is exactly what the pool is for.
			if (!ShaderBindings::IsUserBlockSlot(block.uBinding))
			{
				const char* pExpectedBlockName = ShaderBindings::GetProvidedBlockName(block.uBinding);
				if (pExpectedBlockName == nullptr || std::strcmp(block.Name, pExpectedBlockName) != 0)
				{
					snprintf(sMessage, sizeof(sMessage),
						"the shader '%s' declares the uniform block '%s' in its %s stage at binding %u, "
						"but the engine binds '%s' at %u (the fixed name of the block there) and '%s' at %u",
						sShaderName.GetData(), block.Name, pStageName, block.uBinding,
						ShaderBindings::k_pPerCameraBlockName, ShaderBindings::k_nCameraUniformBuffer,
						ShaderBindings::k_pPreDrawBlockName, ShaderBindings::k_nDrawConstantBuffer);
					outErrorText = sMessage;
					return false;
				}
			}

			if (block.uByteSize > ShaderBindings::k_nDrawConstantBufferByteSize)
			{
				snprintf(sMessage, sizeof(sMessage),
					"the shader '%s' declares the uniform block '%s' in its %s stage with %u byte(s), "
					"more than the %u bytes the engine binds a block with",
					sShaderName.GetData(), block.Name, pStageName, block.uByteSize,
					ShaderBindings::k_nDrawConstantBufferByteSize);
				outErrorText = sMessage;
				return false;
			}
		}

		return true;
	}

	ShaderLibrary& ShaderLibrary::Get()
	{
		// The registry owns this service: it is created here on first use,
		// reports a lookup from any thread but the one that created it, and is
		// destroyed explicitly by EngineServices::ShutdownAll().
		return EngineServices::GetService<ShaderLibrary>("ShaderLibrary");
	}

	void ShaderLibrary::UseDefaultShaderDirectory()
	{
		// The directory's NAME is configuration, not code: VspPaths resolves it
		// against the executable directory (see Common/VspPaths.h).
		m_sShaderDirectory = VspPaths::Get().ResolveShaderDirectory();
	}

	// -------------------------------------------------------------------------
	// Cache entries
	// -------------------------------------------------------------------------
	// An entry is keyed by BOTH names: the file name the caller uses (the asset's
	// identity on disk) and the name the container gives the shader (the asset's
	// identity inside the scene). Matching either is what makes "load by file name"
	// and "reload by metadata name" the same cache line instead of two shaders.
	// -------------------------------------------------------------------------

	const ShaderLibrary::Entry* ShaderLibrary::FindEntry(const String& sShaderName) const
	{
		for (size_t nEntryIndex = 0; nEntryIndex < m_Entries.GetSize(); ++nEntryIndex)
		{
			if (m_Entries[nEntryIndex].sFileName.Equals(sShaderName) ||
				m_Entries[nEntryIndex].sShaderName.Equals(sShaderName))
			{
				return &m_Entries[nEntryIndex];
			}
		}
		return nullptr;
	}

	ShaderLibrary::Entry* ShaderLibrary::FindMutableEntry(const String& sShaderName)
	{
		// The const overload does the search; this one only drops the const so the
		// entry can be released (the cast is safe: the array really is ours).
		return const_cast<Entry*>(FindEntry(sShaderName));
	}

	bool ShaderLibrary::IsEntryLive(const Entry& entry) const
	{
		const Shader* pShader = Scene::Get().FindShader(entry.uShaderHandle);
		if (pShader == nullptr)
		{
			return false;   // Destroyed, or the scene was cleared under the cache.
		}

		// The scene owns the object, so the handle alone is not enough: a recycled
		// slot is a DIFFERENT shader, and answering with it would hand the caller
		// somebody else's metadata. The container name is what an entry is keyed by,
		// so that is what a hit has to match.
		return pShader->GetShaderName().Equals(entry.sShaderName);
	}

	void ShaderLibrary::ReleaseEntry(Entry& entry)
	{
		const NativeObjectHandle uShaderHandle = entry.uShaderHandle;
		Scene::Get().DestroyShader(uShaderHandle);

		for (size_t nEntryIndex = 0; nEntryIndex < m_Entries.GetSize(); ++nEntryIndex)
		{
			if (m_Entries[nEntryIndex].uShaderHandle == uShaderHandle)
			{
				m_Entries.RemoveAt(nEntryIndex);
				return;
			}
		}
	}

	// -------------------------------------------------------------------------
	// Loading
	// -------------------------------------------------------------------------
	// A module says which variant and which pass it belongs to by index, and the
	// container may hand them over in any order, so a module looks both up - and
	// creates them when it is the first one to name them.
	// -------------------------------------------------------------------------
	static Shader::VariantModule* FindOrAddVariant(Shader& shader, uint32 uVariantIndex)
	{
		for (uint32 uVariantSlot = 0; uVariantSlot < shader.GetVariantCount(); ++uVariantSlot)
		{
			Shader::VariantModule* pVariant = shader.GetMutableVariant(uVariantSlot);
			if (pVariant != nullptr && pVariant->uVariantIndex == uVariantIndex)
			{
				return pVariant;
			}
		}

		Shader::VariantModule* pAddedVariant = shader.AddVariant();
		if (pAddedVariant != nullptr)
		{
			pAddedVariant->uVariantIndex = uVariantIndex;
		}
		return pAddedVariant;
	}

	static Shader::PassModule* FindOrAddPass(Shader::VariantModule& variant, uint32 uPassIndex)
	{
		for (uint32 uPassSlot = 0; uPassSlot < variant.uPassCount; ++uPassSlot)
		{
			if (variant.Passes[uPassSlot].uPassIndex == uPassIndex)
			{
				return &variant.Passes[uPassSlot];
			}
		}

		if (variant.uPassCount >= Shader::k_nMaxPassCount)
		{
			return nullptr;
		}

		Shader::PassModule& pass = variant.Passes[variant.uPassCount];
		pass.uPassIndex = uPassIndex;
		snprintf(pass.Name, sizeof(pass.Name), "Pass%u", uPassIndex);
		++variant.uPassCount;
		return &pass;
	}

	NativeObjectHandle ShaderLibrary::LoadShader(const String& sShaderName, String& outErrorText)
	{
		outErrorText = nullptr;

		if (m_sShaderDirectory.IsEmpty())
		{
			UseDefaultShaderDirectory();
		}

		// ONE FILE, ONE SCENE SHADER. A live asset is answered from the cache, so a
		// second direct load cannot produce a second object for the same asset. A
		// cache line whose scene shader is gone (destroyed, or a cleared scene) is
		// released first, so "load/destroy/load" really produces two distinct
		// handles (M-08).
		if (const Entry* pCachedEntry = FindEntry(sShaderName))
		{
			if (IsEntryLive(*pCachedEntry))
			{
				return pCachedEntry->uShaderHandle;
			}
			if (Entry* pStaleEntry = FindMutableEntry(sShaderName))
			{
				ReleaseEntry(*pStaleEntry);
			}
		}

		// The shader is ONE file: the container HLSLCC wrote, holding every
		// module of every kept variant together with its reflection. The engine
		// reads nothing else, so a game ships a single asset per shader. Its
		// directory and its extension are configuration (Common/VspPaths.h).
		const String sContainerPath = VspPathBuilder(m_sShaderDirectory)
			.ToPathWith(sShaderName + VspPaths::Get().GetShaderContainerFileExtension());

		ShaderContainer container;
		if (!container.Load(sContainerPath, outErrorText))
		{
			return k_nInvalidObjectHandle;
		}

		const JsonValue& metadata = container.GetMetadata();

		// The scene object - and the cache key - is named by the CONTAINER, not by the
		// caller's file name: that is the asset's identity, and it is what a reload
		// has to be able to find. The caller's name is kept beside it so the same
		// asset can also be asked for by file name.
		const String sContainerShaderName = metadata.GetMemberString("name", sShaderName.GetData());

		Scene& scene = Scene::Get();
		const NativeObjectHandle uShaderHandle = scene.CreateShader(sContainerShaderName);
		if (uShaderHandle == k_nInvalidObjectHandle)
		{
			outErrorText = "the scene refused a shader slot for '" + sShaderName + "'";
			return k_nInvalidObjectHandle;
		}

		// EVERY failure from here on releases the scene shader it just created: a
		// loop of bad loads must leave the live shader count flat, not leak a slot
		// per attempt (M-08).
		auto failLoad = [&](const String& sReason) -> NativeObjectHandle
		{
			scene.DestroyShader(uShaderHandle);
			outErrorText = sReason;
			return k_nInvalidObjectHandle;
		};

		Shader* pShader = scene.FindShader(uShaderHandle);
		if (pShader == nullptr)
		{
			return failLoad("the shader object vanished while loading '" + sShaderName + "'");
		}

		pShader->SetRenderQueue(metadata.GetMemberUInt32("renderQueue", 2000));

		// ---- Properties ----
		const JsonValue& properties = metadata["properties"];
		for (uint32 uPropertyIndex = 0; uPropertyIndex < properties.GetElementCount(); ++uPropertyIndex)
		{
			const JsonValue& propertyJson = properties.GetElement(uPropertyIndex);

			Shader::Property property;
			strncpy_s(property.Name, sizeof(property.Name),
				propertyJson.GetMemberString("name", "").GetData(), _TRUNCATE);
			strncpy_s(property.DisplayName, sizeof(property.DisplayName),
				propertyJson.GetMemberString("displayName", "").GetData(), _TRUNCATE);

			const String sType = propertyJson.GetMemberString("type", "Float");
			if (sType.Equals("Vector"))       { property.eType = Shader::PropertyType::Vector; }
			else if (sType.Equals("Color"))   { property.eType = Shader::PropertyType::Color; }
			else if (sType.Equals("Texture")) { property.eType = Shader::PropertyType::Texture; }
			else                              { property.eType = Shader::PropertyType::Float; }

			const JsonValue& defaults = propertyJson["defaults"];
			for (uint32 uValueIndex = 0; uValueIndex < 4; ++uValueIndex)
			{
				property.fDefaultValues[uValueIndex] = defaults.GetElement(uValueIndex).GetFloat();
			}

			pShader->AddProperty(property);
		}

		// ---- Keyword groups ----
		const JsonValue& keywordGroups = metadata["keywordGroups"];
		for (uint32 uGroupIndex = 0; uGroupIndex < keywordGroups.GetElementCount(); ++uGroupIndex)
		{
			const JsonValue& groupJson = keywordGroups.GetElement(uGroupIndex);

			Shader::KeywordGroup group;
			strncpy_s(group.Name, sizeof(group.Name), groupJson.GetMemberString("name", "").GetData(), _TRUNCATE);

			const String sKind = groupJson.GetMemberString("kind", "variant");
			if (sKind.Equals("variant_local"))             { group.eKind = Shader::KeywordKind::VariantLocal; }
			else if (sKind.Equals("multi_variant"))        { group.eKind = Shader::KeywordKind::MultiVariant; }
			else if (sKind.Equals("multi_variant_local"))  { group.eKind = Shader::KeywordKind::MultiVariantLocal; }
			else                                           { group.eKind = Shader::KeywordKind::Variant; }

			const JsonValue& states = groupJson["states"];
			for (uint32 uStateIndex = 0;
				uStateIndex < states.GetElementCount() && group.uKeywordStateCount < Shader::k_nMaxKeywordStateCount;
				++uStateIndex)
			{
				strncpy_s(group.KeywordStates[group.uKeywordStateCount], Shader::k_nMaxKeywordNameLength,
					states.GetElement(uStateIndex).GetString().GetData(), _TRUNCATE);
				++group.uKeywordStateCount;
			}

			pShader->AddKeywordGroup(group);
		}

		// ---- Variants, from the identity the metadata carries ----
		// The modules below arrive variant by variant; this is what gives a
		// variant its keyword key and the state each group is in, which is how a
		// material picks one.
		const JsonValue& variants = metadata["variants"];
		for (uint32 uVariantJsonIndex = 0; uVariantJsonIndex < variants.GetElementCount(); ++uVariantJsonIndex)
		{
			const JsonValue& variantJson = variants.GetElement(uVariantJsonIndex);

			Shader::VariantModule* pVariant = pShader->AddVariant();
			if (pVariant == nullptr)
			{
				LOG_WARNING(kLogTag, "Shader '{}' has more variants than the engine keeps; the rest is ignored.",
					sShaderName.GetData());
				break;
			}

			pVariant->uVariantIndex = variantJson.GetMemberUInt32("index", uVariantJsonIndex);
			strncpy_s(pVariant->Key, sizeof(pVariant->Key),
				variantJson.GetMemberString("key", "").GetData(), _TRUNCATE);

			const JsonValue& stateIndices = variantJson["keywordStateIndices"];
			for (uint32 uGroupIndex = 0;
				uGroupIndex < stateIndices.GetElementCount() && uGroupIndex < Shader::k_nMaxKeywordGroupCount;
				++uGroupIndex)
			{
				pVariant->uKeywordStateIndices[uGroupIndex] = stateIndices.GetElement(uGroupIndex).GetUInt32();
			}
		}

		// ---- The LIGHT MODE of every pass, out of the metadata ----
		// A Pass block declares what it is FOR - the lit pass of a shader, the one
		// that renders a shadow map, the one that writes depth - and a pipeline
		// reads it to find the pass it wants instead of assuming that pass 0 is the
		// lit one. The container's metadata carries one entry per pass, keyed by the
		// pass INDEX, so a module of any pass can be given the mode its block stated.
		char sPassLightModes[Shader::k_nMaxPassCount][Shader::k_nMaxKeywordNameLength] = {};
		const JsonValue& metadataPasses = metadata["passes"];
		for (uint32 uMetadataPassIndex = 0; uMetadataPassIndex < metadataPasses.GetElementCount(); ++uMetadataPassIndex)
		{
			const JsonValue& passJson = metadataPasses.GetElement(uMetadataPassIndex);
			const uint32 uPassIndex = passJson.GetMemberUInt32("index", uMetadataPassIndex);
			if (uPassIndex >= Shader::k_nMaxPassCount)
			{
				continue;
			}

			strncpy_s(sPassLightModes[uPassIndex], Shader::k_nMaxKeywordNameLength,
				passJson.GetMemberString("lightMode", "Forward").GetData(), _TRUNCATE);
		}

		// ---- The modules, straight out of the container's index table ----
		for (uint32 uEntryIndex = 0; uEntryIndex < container.GetEntryCount(); ++uEntryIndex)
		{
			const ShaderContainer::Entry* pEntry = container.GetEntry(uEntryIndex);
			if (pEntry == nullptr || pEntry->uStageIndex >= k_nShaderStageCount)
			{
				continue;
			}

			Shader::VariantModule* pVariant = FindOrAddVariant(*pShader, pEntry->uVariantIndex);
			if (pVariant == nullptr)
			{
				return failLoad("the shader '" + sShaderName + "' describes more variants than the engine keeps");
			}

			const uint32 uPassIndex = pEntry->uPassIndex;
			Shader::PassModule* pPass = FindOrAddPass(*pVariant, uPassIndex);
			if (pPass == nullptr)
			{
				return failLoad("the shader '" + sShaderName + "' describes more passes than the engine keeps");
			}

			strncpy_s(pPass->Name, sizeof(pPass->Name), pEntry->PassName, _TRUNCATE);
			strncpy_s(pPass->LightMode, sizeof(pPass->LightMode), sPassLightModes[uPassIndex], _TRUNCATE);

			Shader::StageModule& stage = pPass->Stages[pEntry->uStageIndex];
			strncpy_s(stage.EntryPointName, sizeof(stage.EntryPointName), pEntry->EntryPointName, _TRUNCATE);

			stage.uInputCount = pEntry->uInputCount;
			stage.uOutputCount = pEntry->uOutputCount;
			stage.uLargestConstantBufferByteSize = pEntry->uLargestConstantBufferByteSize;

			stage.SpirvWords.assign(pEntry->pSpirvWords, pEntry->pSpirvWords + pEntry->uSpirvWordCount);
			if (stage.SpirvWords[0] != 0x07230203u)
			{
				return failLoad("the '" + sShaderName + "' container holds a module that is not SPIR-V");
			}

			// The bindings HLSLCC assigned to this stage. Every stage of every
			// variant carries them, so a shader that does not fit the engine's
			// set is rejected no matter which variant is drawn.
			for (uint32 uResourceIndex = 0; uResourceIndex < pEntry->uResourceCount; ++uResourceIndex)
			{
				const Vsfo::Resource& containerResource = pEntry->pResources[uResourceIndex];

				Shader::ResourceBinding resource;
				strncpy_s(resource.Name, sizeof(resource.Name), containerResource.Name, _TRUNCATE);
				resource.eKind = static_cast<ShaderResourceKind>(containerResource.uKind);
				resource.uDescriptorSet = containerResource.uDescriptorSet;
				resource.uBinding = containerResource.uBinding;
				resource.uDescriptorCount = containerResource.uDescriptorCount;

				if (!stage.AddResource(resource))
				{
					char sMessage[256] = {};
					snprintf(sMessage, sizeof(sMessage),
						"the shader '%s' declares more than %u resources in its %s stage",
						sShaderName.GetData(), Shader::k_nMaxStageResourceCount, pEntry->StageName);
					return failLoad(sMessage);
				}
			}

			// The uniform blocks the stage declares: which binding each lives at
			// and how big it is, which is what a pipeline sizes its own block
			// against.
			for (uint32 uBlockIndex = 0; uBlockIndex < pEntry->uConstantBufferCount; ++uBlockIndex)
			{
				const Vsfo::ConstantBuffer& containerBlock = pEntry->pConstantBuffers[uBlockIndex];

				Shader::ConstantBufferBinding block;
				strncpy_s(block.Name, sizeof(block.Name), containerBlock.Name, _TRUNCATE);
				block.uBinding = containerBlock.uBinding;
				block.uByteSize = containerBlock.uByteSize;
				block.uMemberCount = containerBlock.uMemberCount;

				if (!stage.AddConstantBuffer(block))
				{
					char sMessage[256] = {};
					snprintf(sMessage, sizeof(sMessage),
						"the shader '%s' declares more than %u uniform blocks in its %s stage",
						sShaderName.GetData(), Shader::k_nMaxStageConstantBufferCount, pEntry->StageName);
					return failLoad(sMessage);
				}
			}

			if (!ValidateStageBindings(sShaderName, pEntry->StageName, stage, outErrorText))
			{
				return failLoad(outErrorText);
			}
		}

		if (!pShader->IsValid())
		{
			return failLoad("the shader '" + sShaderName + "' container holds no module");
		}

		Entry entry;
		entry.sFileName = sShaderName;
		entry.sShaderName = sContainerShaderName;
		entry.uShaderHandle = uShaderHandle;
		m_Entries.Add(entry);

		LOG_INFO(kLogTag, "Loaded shader '{}' ({} variant(s), {} property(ies), {} keyword group(s)).",
			pShader->GetShaderName().GetData(),
			pShader->GetVariantCount(),
			pShader->GetPropertyCount(),
			pShader->GetKeywordGroupCount());
		return uShaderHandle;
	}


	NativeObjectHandle ShaderLibrary::FindOrLoadShader(const String& sShaderName, String& outErrorText)
	{
		outErrorText = nullptr;

		// A cache hit has to be VALIDATED against the live scene object: the scene
		// owns the object, so anything that destroyed it (a DestroyShader, a
		// Scene::Clear) makes the cache line stale, and a stale line must reload
		// rather than answer with a handle nobody can resolve.
		if (const Entry* pEntry = FindEntry(sShaderName))
		{
			if (IsEntryLive(*pEntry))
			{
				return pEntry->uShaderHandle;
			}
			if (Entry* pStaleEntry = FindMutableEntry(sShaderName))
			{
				ReleaseEntry(*pStaleEntry);
			}
		}

		if (m_sShaderDirectory.IsEmpty())
		{
			UseDefaultShaderDirectory();
		}
		return LoadShader(sShaderName, outErrorText);
	}

	NativeObjectHandle ShaderLibrary::CreateMaterial(NativeObjectHandle uShaderHandle, String& outErrorText)
	{
		outErrorText = nullptr;

		const NativeObjectHandle uMaterialHandle = Scene::Get().CreateMaterial(uShaderHandle);
		if (uMaterialHandle == k_nInvalidObjectHandle)
		{
			outErrorText = "the scene refused to create a material";
		}
		return uMaterialHandle;
	}

	// -------------------------------------------------------------------------
	// Lifetime and invalidation
	// -------------------------------------------------------------------------

	bool ShaderLibrary::DestroyShader(NativeObjectHandle uShaderHandle)
	{
		// The cache line goes FIRST, whatever the scene says: a shader the library
		// loaded is never left cached after the caller released its handle.
		for (size_t nEntryIndex = 0; nEntryIndex < m_Entries.GetSize(); ++nEntryIndex)
		{
			if (m_Entries[nEntryIndex].uShaderHandle == uShaderHandle)
			{
				m_Entries.RemoveAt(nEntryIndex);
				break;
			}
		}

		// A handle the library did not load (a scene shader created directly) is
		// still destroyed: the scene is the owner, and "destroy this handle" is the
		// caller's request. A handle that is not live is answered false.
		return Scene::Get().DestroyShader(uShaderHandle);
	}

	bool ShaderLibrary::InvalidateShader(const String& sShaderName)
	{
		Entry* pEntry = FindMutableEntry(sShaderName);
		if (pEntry == nullptr)
		{
			return false;
		}

		ReleaseEntry(*pEntry);
		return true;
	}

	NativeObjectHandle ShaderLibrary::ReloadShader(const String& sShaderName, String& outErrorText)
	{
		outErrorText = nullptr;

		// Invalidate one name, then read it again. The old scene shader is destroyed
		// BEFORE the load, so a changed .vsfo produces a new object with new metadata
		// instead of the caller being handed the cached, stale one.
		InvalidateShader(sShaderName);

		if (m_sShaderDirectory.IsEmpty())
		{
			UseDefaultShaderDirectory();
		}
		return LoadShader(sShaderName, outErrorText);
	}

	void ShaderLibrary::ClearCache()
	{
		// Clearing the MAP is not clearing the CACHE: the scene shaders the entries
		// named are the resources, and forgetting them would leave unremovable
		// objects in the scene (M-08). They are destroyed here, so their handles stop
		// resolving exactly like any other destroyed handle.
		Scene& scene = Scene::Get();
		for (size_t nEntryIndex = 0; nEntryIndex < m_Entries.GetSize(); ++nEntryIndex)
		{
			scene.DestroyShader(m_Entries[nEntryIndex].uShaderHandle);
		}
		m_Entries.Clear();
	}
}

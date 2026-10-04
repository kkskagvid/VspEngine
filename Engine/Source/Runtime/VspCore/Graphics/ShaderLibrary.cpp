#include "RuntimePCH.h"

#include <cstdio>
#include <cstring>

#include "Classes/Scene.h"
#include "Common/PlatformMisc.h"
#include "Common/VspPathBuilder.h"
#include "Common/VspPaths.h"
#include "Core/EngineServices.h"
#include "Core/Json/JsonReader.h"
#include "Core/Logging/Log.h"
#include "Graphics/ShaderBindings.h"
#include "Graphics/ShaderContainer.h"
#include "Graphics/ShaderLibrary.h"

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
		const VspString& sShaderName,
		const char* pStageName,
		const Shader::StageModule& stage,
		VspString& outErrorText)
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

	const ShaderLibrary::Entry* ShaderLibrary::FindEntry(const VspString& sShaderName) const
	{
		for (size_t nEntryIndex = 0; nEntryIndex < m_Entries.GetSize(); ++nEntryIndex)
		{
			if (m_Entries[nEntryIndex].sName.Equals(sShaderName))
			{
				return &m_Entries[nEntryIndex];
			}
		}
		return nullptr;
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

	NativeObjectHandle ShaderLibrary::LoadShader(const VspString& sShaderName, VspString& outErrorText)
	{
		outErrorText = nullptr;

		// The shader is ONE file: the container HLSLCC wrote, holding every
		// module of every kept variant together with its reflection. The engine
		// reads nothing else, so a game ships a single asset per shader. Its
		// directory and its extension are configuration (Common/VspPaths.h).
		const VspString sContainerPath = VspPathBuilder(m_sShaderDirectory)
			.ToPathWith(sShaderName + VspPaths::Get().GetShaderContainerFileExtension());

		ShaderContainer container;
		if (!container.Load(sContainerPath, outErrorText))
		{
			return k_nInvalidObjectHandle;
		}

		const JsonValue& metadata = container.GetMetadata();

		Scene& scene = Scene::Get();
		const NativeObjectHandle uShaderHandle = scene.CreateShader(metadata.GetMemberString("name", sShaderName.GetData()));
		if (uShaderHandle == k_nInvalidObjectHandle)
		{
			outErrorText = "the scene refused a shader slot for '" + sShaderName + "'";
			return k_nInvalidObjectHandle;
		}

		Shader* pShader = scene.FindShader(uShaderHandle);
		if (pShader == nullptr)
		{
			outErrorText = "the shader object vanished while loading '" + sShaderName + "'";
			return k_nInvalidObjectHandle;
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

			const VspString sType = propertyJson.GetMemberString("type", "Float");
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

			const VspString sKind = groupJson.GetMemberString("kind", "variant");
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
				outErrorText = "the shader '" + sShaderName + "' describes more variants than the engine keeps";
				return k_nInvalidObjectHandle;
			}

			const uint32 uPassIndex = pEntry->uPassIndex;
			Shader::PassModule* pPass = FindOrAddPass(*pVariant, uPassIndex);
			if (pPass == nullptr)
			{
				outErrorText = "the shader '" + sShaderName + "' describes more passes than the engine keeps";
				return k_nInvalidObjectHandle;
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
				outErrorText = "the '" + sShaderName + "' container holds a module that is not SPIR-V";
				return k_nInvalidObjectHandle;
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
					outErrorText = sMessage;
					return k_nInvalidObjectHandle;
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
					outErrorText = sMessage;
					return k_nInvalidObjectHandle;
				}
			}

			if (!ValidateStageBindings(sShaderName, pEntry->StageName, stage, outErrorText))
			{
				return k_nInvalidObjectHandle;
			}
		}

		if (!pShader->IsValid())
		{
			outErrorText = "the shader '" + sShaderName + "' container holds no module";
			return k_nInvalidObjectHandle;
		}

		Entry entry;
		entry.sName = sShaderName;
		entry.uShaderHandle = uShaderHandle;
		m_Entries.Add(entry);

		LOG_INFO(kLogTag, "Loaded shader '{}' ({} variant(s), {} property(ies), {} keyword group(s)).",
			pShader->GetShaderName().GetData(),
			pShader->GetVariantCount(),
			pShader->GetPropertyCount(),
			pShader->GetKeywordGroupCount());
		return uShaderHandle;
	}


	NativeObjectHandle ShaderLibrary::FindOrLoadShader(const VspString& sShaderName, VspString& outErrorText)
	{
		outErrorText = nullptr;

		const Entry* pEntry = FindEntry(sShaderName);
		if (pEntry != nullptr && Scene::Get().FindShader(pEntry->uShaderHandle) != nullptr)
		{
			return pEntry->uShaderHandle;
		}

		if (m_sShaderDirectory.IsEmpty())
		{
			UseDefaultShaderDirectory();
		}
		return LoadShader(sShaderName, outErrorText);
	}

	NativeObjectHandle ShaderLibrary::CreateMaterial(NativeObjectHandle uShaderHandle, VspString& outErrorText)
	{
		outErrorText = nullptr;

		const NativeObjectHandle uMaterialHandle = Scene::Get().CreateMaterial(uShaderHandle);
		if (uMaterialHandle == k_nInvalidObjectHandle)
		{
			outErrorText = "the scene refused to create a material";
		}
		return uMaterialHandle;
	}
}

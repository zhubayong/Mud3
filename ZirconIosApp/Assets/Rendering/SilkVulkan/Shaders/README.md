# Precompiled SPIR-V shaders (iOS 18.1)

These four SPIR-V modules are copied byte-for-byte from the Android shell's
`ZDApp/Assets/Rendering/SilkVulkan/Shaders/` directory so both mobile targets
draw with the same shaders:

| File | Source |
|---|---|
| `Line.frag.spv` | `ZDApp/Assets/Rendering/SilkVulkan/Shaders/Line.frag.spv` |
| `Line.vert.spv` | `ZDApp/Assets/Rendering/SilkVulkan/Shaders/Line.vert.spv` |
| `Texture.frag.spv` | `ZDApp/Assets/Rendering/SilkVulkan/Shaders/Texture.frag.spv` |
| `Texture.vert.spv` | `ZDApp/Assets/Rendering/SilkVulkan/Shaders/Texture.vert.spv` |

The matching `.vert` / `.frag` GLSL sources are copied as well for reference.
`SilkVulkanRenderingPipeline` loads the `.spv` files at runtime because the
iOS target has no shaderc native library. SHA-256 values are recorded in the
pipeline `copy_audit.txt`; `scripts/check-ios-source.ps1` re-verifies them
against the Android shell source before every handoff.

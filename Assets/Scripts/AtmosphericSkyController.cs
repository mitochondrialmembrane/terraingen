using UnityEngine;

[ExecuteInEditMode]
public class AtmosphericSkyController : MonoBehaviour
{
    [Header("Sky Material")]
    public Material skyMaterial;
    
    [Header("Sky Colors")]
    [ColorUsage(false, true)]
    public Color skyColor = new Color(0.5f, 0.7f, 1.0f, 1.0f);
    [ColorUsage(false, true)]
    public Color horizonColor = new Color(1.0f, 0.95f, 0.8f, 1.0f);
    // Note: These colors are not used in the new atmospheric scattering shader
    // The sky colors are now calculated based on physical scattering parameters
    
    [Header("Atmosphere Settings")]
    [Range(0.001f, 0.1f)]
    public float krESun = 0.05f;
    [Range(0.0001f, 0.1f)]
    public float kmESun = 0.03f;
    [Range(0.001f, 0.1f)]
    public float kr4PI = 0.031416f;
    [Range(0.001f, 0.1f)]
    public float km4PI = 0.018850f;
    [Range(0.0f, 2.0f)]
    public float scale = 0.01f;
    [Range(0.0f, 5.0f)]
    public float invScaleDepth = 4.0f;
    [Range(0.00f, 10.0f)]
    public float scaleOverScaleDepth = 0.0025f;
    [Range(-0.999f, 0.999f)]
    public float g = 0.76f;
    
    [Header("Sun Settings")]
    public Light sunLight;
    // Note: Sun intensity, size, and color are now controlled by the scattering coefficients
    // in the atmosphere settings above
    
    [Header("Auto Setup")]
    public bool autoSetup = true;
    public bool usePlanetRadius = true;
    public float innerRadius = 6000f;
    public float thickness = 100f;
    
    private Camera mainCamera;
    
    void Start()
    {
        if (Camera.main == null)
        {
            Debug.LogWarning("AtmosphericSkyController: No camera found!");
            return;
        }
        if (skyMaterial == null)
        {
            Debug.LogWarning("AtmosphericSkyController: No sky material found!");
            return;
        }

        if (sunLight == null)
        {
            Debug.LogWarning("AtmosphericSkyController: No sun light found!");
            return;
        }
        
        if (autoSetup)
        {
            SetupAtmosphericSky();
        }
    }
    
    void Update()
    {
        if (skyMaterial != null)
        {
            UpdateSkyMaterial();
        }
    }
    
    void SetupAtmosphericSky()
    {
        
        // Set up camera
        mainCamera = Camera.main;

        // Set the skybox material
        RenderSettings.skybox = skyMaterial;
        Debug.Log("Skybox material set: " + (RenderSettings.skybox != null ? RenderSettings.skybox.name : "null"));
        
        // Set camera clear flags
        mainCamera.clearFlags = CameraClearFlags.Skybox;
        Debug.Log("Camera clear flags set to: " + mainCamera.clearFlags);
        skyMaterial.SetVector("_CameraDir", mainCamera.transform.forward);
        
        // Find sun light if not assigned
        if (sunLight == null)
        {
            sunLight = FindObjectOfType<Light>();
        }

    }
    
    void UpdateSkyMaterial()
    {
        if (skyMaterial == null) return;

        //Debug.Log("update sky material");
        
        // Update light direction
        if (sunLight != null)
        {
            skyMaterial.SetVector("_LightDir", -sunLight.transform.forward);
        }
        
        // Update wavelength parameters (1/pow(wavelength,4) for RGB)
        Vector4 invWavelength = new Vector4(1.0f / Mathf.Pow(0.650f, 4.0f), 1.0f / Mathf.Pow(0.570f, 4.0f), 1.0f / Mathf.Pow(0.475f, 4.0f), 0.0f);
        skyMaterial.SetVector("_InvWavelength", invWavelength);
        
        // Update planet and atmosphere radius
        if (usePlanetRadius && innerRadius > 0)
        {
            skyMaterial.SetFloat("_InnerRadius", innerRadius);
            skyMaterial.SetFloat("_OuterRadius", innerRadius + thickness);
        }
        else
        {
            // Default values if not using planet radius
            skyMaterial.SetFloat("_InnerRadius", 6360.0f);
            skyMaterial.SetFloat("_OuterRadius", 6420.0f);
        }
        
        // Update scattering coefficients
        skyMaterial.SetFloat("_KrESun", krESun);
        skyMaterial.SetFloat("_KmESun", kmESun);
        skyMaterial.SetFloat("_Kr4PI", kr4PI);
        skyMaterial.SetFloat("_Km4PI", km4PI);
        
        // Update scale parameters
        skyMaterial.SetFloat("_Scale", scale);
        skyMaterial.SetFloat("_InvScaleDepth", invScaleDepth);
        skyMaterial.SetFloat("_ScaleOverScaleDepth", scaleOverScaleDepth);
        
        // Update Mie anisotropy
        skyMaterial.SetFloat("_G", g);

        if (mainCamera != null)
        {
            skyMaterial.SetVector("_CameraDir", mainCamera.transform.forward);
        }
    }
    
    // Public method to update planet radius (called from GenerateSphere)
    public void SetPlanetRadius(float radius)
    {
        Debug.Log("set planet radius: " + radius);
        innerRadius = radius;
        if (usePlanetRadius && skyMaterial != null)
        {
            skyMaterial.SetFloat("_InnerRadius", innerRadius);
            skyMaterial.SetFloat("_OuterRadius", innerRadius + thickness);
        }
    }
    
    // Method to sync with existing sun light from GenerateSphere
    public void SyncWithSunLight(Light light)
    {
        Debug.Log("sync");
        sunLight = light;
        UpdateSkyMaterial();
    }

    
    void OnValidate()
    {
        if (Application.isPlaying)
        {
            UpdateSkyMaterial();
        }
    }
    
    void OnDestroy()
    {
        // Clean up material if we created it
        if (skyMaterial != null && autoSetup)
        {
            if (Application.isPlaying)
            {
                Destroy(skyMaterial);
            }
            else
            {
                DestroyImmediate(skyMaterial);
            }
        }
    }
}

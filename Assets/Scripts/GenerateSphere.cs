using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using MIConvexHull;
using Unity.Mathematics;

public struct Vertex {
    public float3 position;
    public uint3 faces0;
    public uint3 faces1;
    public uint type;
    public uint id;
    public float c;
    public float a;
    public float w;
    public float p;
    public float b;
}

public struct Edge {
    public uint2 faces;
    public uint2 vertices;
    public int toSubdivide;
    public uint complement;
    public uint type;
}

public struct Face {
    public uint3 vertices;
    public uint3 edges;
    public int toSubdivide;
}

public class GenerateSphere : MonoBehaviour
{
    public int numSamples = 10000;
    public float radius = 6000f;
    public float minDistance = 100f;
    public Texture2D terrainMap;
    public Texture2D elevationMap;
    public Texture2D ageMap;
    public Texture2D humidityMap;
    public Texture2D plateauMap;
    public Texture2D hillMap;
    public float zeroLOD = 40f;
    public int maxLOD = 10;
    public int framesBetweenUpdate = 10;
    public float minElevation = -10f;
    public float maxElevation = 10f;
    public Texture2D grassTex;
    public Texture2D waterTex;
    public Texture2D snowTex;
    public Texture2D rockTex;
    public Light sunLight;
    
    [Header("Atmospheric Sky")]
    public AtmosphericSkyController skyController;

    // Snow parameters
    public float snowHeight = 1000.0f;
    public float snowSlope = 0.6f;
    public float snowBlend = 2.5f;
    public float snowNoiseScale = 200.0f;
    public float snowNoiseStrength = 0.4f;
    public Color snowColor = new Color(0.92f, 0.94f, 0.96f, 1.0f);
    public float snowTiling = 1.0f;

    // Grass parameters
    public float grassTiling = 1.0f;
    
    // Rock parameters
    public float rockSlope = 0.4f;
    public float rockBlend = 3.0f;
    public float rockNoiseScale = 150.0f;
    public float rockNoiseStrength = 0.3f;
    public Color rockColor = new Color(0.4f, 0.4f, 0.4f, 1.0f);
    public float rockTiling = 1.0f;

    public ComputeShader initializeBuffersShader;
    public ComputeShader determineSubdivisionsShader;
    public ComputeShader subdivideEdgesShader;
    public ComputeShader subdivideFacesShader;
    public ComputeShader outputShader;
    public Material terrainMaterial;

    GraphicsBuffer baseVertexBuffer;
    GraphicsBuffer baseEdgeBuffer;
    GraphicsBuffer baseTriangleBuffer;

    GraphicsBuffer triangleColors;

    GraphicsBuffer vertexBuffer;
    GraphicsBuffer edgeBuffer;
    GraphicsBuffer triangleBuffer;

    GraphicsBuffer terrainVerticesBuffer;
    GraphicsBuffer terrainNormalsBuffer;
    GraphicsBuffer terrainTypesBuffer;

    int maxOutVertices;
    int maxOutEdges;
    int maxOutTriangles;
    int baseVertexDispatchCount;
    int baseEdgeDispatchCount;
    int baseFaceDispatchCount;
    int faceCount;
    int edgeCount;
    int vertexCount;
    int baseEdgeCount;
    int baseFaceCount;
    int baseVertexCount;


    class Vertex3 : IVertex {
        public double[] Position { get; set; }
        public Vector3 AsVector3 => new Vector3((float)Position[0], (float)Position[1], (float)Position[2]);

        public Vertex3(Vector3 v) {
            Position = new double[] { v.x, v.y, v.z };
        }
    }
    
    // Start is called before the first frame update
    void Start() {
        if (!Application.isPlaying)
            return;
            
        // Check for missing components
        if (terrainMaterial == null)
        {
            Debug.LogError("GenerateSphere: terrainMaterial is not assigned!");
        }
        if (sunLight == null)
        {
            Debug.LogError("GenerateSphere: sunLight is not assigned!");
        }
        if (skyController == null)
        {
            Debug.LogWarning("GenerateSphere: skyController is not assigned!");
        }
        

        List<Vertex3> points = new List<Vertex3>();
        List<Vertex> meshVertices = new();
        List<Edge> meshEdges = new();
        List<Face> meshTriangles = new();
        Dictionary<Vector3, int> vertexIndexMap = new();
        Dictionary<(int, int), int> edgeIndexMap = new();
        GeneratePoissonPointsOnSphere(points, meshVertices, vertexIndexMap);

        var result = ConvexHull.Create<Vertex3, DefaultConvexFace<Vertex3>>(points);

        var hull = result.Result;


        if (hull == null) {
            Debug.Log("Convex hull generation failed: " + result.ErrorMessage);
        }


        foreach (var face in hull.Faces) {
            Vector3 a = face.Vertices[0].AsVector3;
            Vector3 b = face.Vertices[1].AsVector3;
            Vector3 c = face.Vertices[2].AsVector3;

            int ia = vertexIndexMap[a];
            int ib = vertexIndexMap[b];
            int ic = vertexIndexMap[c];

            // Define edges as undirected pairs (smaller index first)
            int[] verts = new[] { ia, ib, ic };
            int[] faceEdges = new int[3];

            
            for (int i = 0; i < 3; i++) {
                int v1 = verts[i];
                int v2 = verts[(i + 1) % 3];

                Vertex v = meshVertices[v1];
                for (int j = 0; j < 6; j++) {
                    if (j < 3) {
                        if (v.faces0[j] == uint.MaxValue) {
                            v.faces0[j] = (uint) meshTriangles.Count;
                            break;
                        }
                    }
                    else {
                        if (v.faces1[j % 3] == uint.MaxValue) {
                            v.faces1[j % 3] = (uint) meshTriangles.Count;
                            break;
                        }
                    }
                }
                meshVertices[verts[i]] = v;

                var edgeKey = (Mathf.Min(v1, v2), Mathf.Max(v1, v2));

                if (!edgeIndexMap.TryGetValue(edgeKey, out int edgeIdx)) {
                    edgeIdx = meshEdges.Count;
                    edgeIndexMap[edgeKey] = edgeIdx;

                    uint edgeType = (uint) ((meshVertices[v1].type == 1 || meshVertices[v2].type == 1) ? 1 : 3);

                    meshEdges.Add(new Edge {
                        vertices = new uint2((uint)edgeKey.Item1, (uint)edgeKey.Item2),
                        faces = new uint2(uint.MaxValue, uint.MaxValue),
                        toSubdivide = 0,
                        complement = 0,
                        type = edgeType,
                    });
                }

                faceEdges[i] = edgeIdx;

                // Update face indices on edge (assumes convex hull => 2 max)
                Edge edge = meshEdges[edgeIdx];
                if (edge.vertices.x == (uint) v1) {
                    edge.faces.x = (uint)meshTriangles.Count;
                }
                else {
                    edge.faces.y = (uint)meshTriangles.Count;
                }
                meshEdges[edgeIdx] = edge; 
            }

            meshTriangles.Add(new Face {
                vertices = new uint3((uint)ia, (uint)ib, (uint)ic),
                edges = new uint3((uint)faceEdges[0], (uint)faceEdges[1], (uint)faceEdges[2]),
                toSubdivide = 0
            });
        }

        foreach (Vertex v in meshVertices) {
            int ct = 0;
            for (int i = 0; i < 6; i++) {
                if (i < 3) {
                    if (v.faces0[i] == uint.MaxValue) {
                        break;
                    }
                }
                else {
                    if (v.faces1[i % 3] == uint.MaxValue) {
                        break;
                    }
                }
                ct++;
            }
            Debug.Log(ct);
        }

        maxOutVertices = meshVertices.Count * 4;
        maxOutEdges = meshEdges.Count * 4;
        maxOutTriangles = meshTriangles.Count * 4;

        
        int vertexSize = sizeof(float) * 8 + sizeof(uint) * 8;
        int edgeSize = sizeof(uint) * 7;
        int triangleSize = sizeof(uint) * 7;
        baseVertexBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, meshVertices.Count, vertexSize);
        baseEdgeBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, meshEdges.Count, edgeSize);
        baseTriangleBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, meshTriangles.Count, triangleSize);

        triangleColors = new GraphicsBuffer(GraphicsBuffer.Target.Structured, maxOutTriangles, sizeof(float) * 3);

        vertexBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, maxOutVertices, vertexSize);
        edgeBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, maxOutEdges, edgeSize);
        triangleBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, maxOutTriangles, triangleSize);

        terrainVerticesBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, maxOutTriangles * 3, sizeof(float) * 3);
        terrainNormalsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, maxOutTriangles * 3, sizeof(float) * 3);
        terrainTypesBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, maxOutTriangles * 3, sizeof(uint));

        baseVertexBuffer.SetData(meshVertices);
        baseEdgeBuffer.SetData(meshEdges);
        baseTriangleBuffer.SetData(meshTriangles);
        
        int vertexKernel = initializeBuffersShader.FindKernel("VertexMain");
        int edgeKernel = initializeBuffersShader.FindKernel("EdgeMain");
        int triangleKernel = initializeBuffersShader.FindKernel("TriangleMain");
        initializeBuffersShader.SetBuffer(vertexKernel, "origVertices", baseVertexBuffer);
        initializeBuffersShader.SetBuffer(vertexKernel, "newVertices", vertexBuffer);
        initializeBuffersShader.SetBuffer(edgeKernel, "origEdges", baseEdgeBuffer);
        initializeBuffersShader.SetBuffer(edgeKernel, "newEdges", edgeBuffer);
        initializeBuffersShader.SetBuffer(triangleKernel, "origTriangles", baseTriangleBuffer);
        initializeBuffersShader.SetBuffer(triangleKernel, "newTriangles", triangleBuffer);

        int outputKernel = outputShader.FindKernel("CSMain");
        outputShader.SetBuffer(outputKernel, "inputTriangles", baseTriangleBuffer);
        outputShader.SetBuffer(outputKernel, "inputVertices", baseVertexBuffer);
        outputShader.SetBuffer(outputKernel, "terrainVertices", terrainVerticesBuffer);
        outputShader.SetBuffer(outputKernel, "terrainNormals", terrainNormalsBuffer);
        outputShader.SetBuffer(outputKernel, "terrainTypes", terrainTypesBuffer);

        int determineSubdivisionsKernel = determineSubdivisionsShader.FindKernel("CSMain");
        int subdivideEdgesKernel = subdivideEdgesShader.FindKernel("CSMain");
        int subdivideFacesKernel = subdivideFacesShader.FindKernel("CSMain");
        determineSubdivisionsShader.SetBuffer(determineSubdivisionsKernel, "triangles", triangleBuffer);
        determineSubdivisionsShader.SetBuffer(determineSubdivisionsKernel, "edges", edgeBuffer);
        determineSubdivisionsShader.SetBuffer(determineSubdivisionsKernel, "vertices", vertexBuffer);
        subdivideEdgesShader.SetBuffer(subdivideEdgesKernel, "triangles", triangleBuffer);
        subdivideEdgesShader.SetBuffer(subdivideEdgesKernel, "edges", edgeBuffer);
        subdivideEdgesShader.SetBuffer(subdivideEdgesKernel, "vertices", vertexBuffer);
        subdivideEdgesShader.SetInt("_MaxLOD", maxLOD);
        subdivideEdgesShader.SetFloat("_Radius", radius);
        subdivideFacesShader.SetBuffer(subdivideFacesKernel, "triangles", triangleBuffer);
        subdivideFacesShader.SetBuffer(subdivideFacesKernel, "edges", edgeBuffer);
        subdivideFacesShader.SetBuffer(subdivideFacesKernel, "vertices", vertexBuffer);

        faceCount = meshTriangles.Count;
        baseFaceCount = faceCount;
        edgeCount = meshEdges.Count;
        baseEdgeCount = edgeCount;
        vertexCount = meshVertices.Count;
        baseVertexCount = vertexCount;

        baseVertexDispatchCount = Mathf.CeilToInt((float) meshVertices.Count / 64);
        baseEdgeDispatchCount = Mathf.CeilToInt((float) meshEdges.Count / 64);
        baseFaceDispatchCount = Mathf.CeilToInt((float) meshTriangles.Count / 64);

        outputShader.SetInt("_NumInputTriangles", faceCount);
        outputShader.Dispatch(outputKernel, baseFaceDispatchCount, 1, 1);

        Vector3[] colors = new Vector3[maxOutTriangles];
        System.Random rng = new System.Random();

        for (int i = 0; i < maxOutTriangles; i++)
        {
            colors[i] = new Vector3(
                (float)rng.NextDouble(),
                (float)rng.NextDouble(),
                (float)rng.NextDouble()
            );
        }
        triangleColors.SetData(colors);

        if (terrainMaterial != null)
        {
            terrainMaterial.SetBuffer("outputVertices", terrainVerticesBuffer);
            terrainMaterial.SetBuffer("outputNormals", terrainNormalsBuffer);
            terrainMaterial.SetBuffer("outputTypes", terrainTypesBuffer);
            terrainMaterial.SetBuffer("triangleColors", triangleColors);

            terrainMaterial.SetFloat("_BaseTileFactor", 50f);
            terrainMaterial.SetFloat("_ReferenceDistance", 100f);
            terrainMaterial.SetFloat("_TileFalloffPower", 1f);
            terrainMaterial.SetFloat("_GrassTiling", grassTiling);
            terrainMaterial.SetTexture("_TerrainTex", grassTex);
            terrainMaterial.SetTexture("_WaterTex", waterTex);
            terrainMaterial.SetTexture("_SnowTex", snowTex);
            terrainMaterial.SetTexture("_RockTex", rockTex);

            // Set snow parameters
            terrainMaterial.SetFloat("_SnowHeight", snowHeight);
            terrainMaterial.SetFloat("_SnowSlope", snowSlope);
            terrainMaterial.SetFloat("_SnowBlend", snowBlend);
            terrainMaterial.SetFloat("_SnowNoiseScale", snowNoiseScale);
            terrainMaterial.SetFloat("_SnowNoiseStrength", snowNoiseStrength);
            terrainMaterial.SetColor("_SnowColor", snowColor);
            terrainMaterial.SetFloat("_SnowTiling", snowTiling);

            // Set rock parameters
            terrainMaterial.SetFloat("_RockSlope", rockSlope);
            terrainMaterial.SetFloat("_RockBlend", rockBlend);
            terrainMaterial.SetFloat("_RockNoiseScale", rockNoiseScale);
            terrainMaterial.SetFloat("_RockNoiseStrength", rockNoiseStrength);
            terrainMaterial.SetColor("_RockColor", rockColor);
            terrainMaterial.SetFloat("_RockTiling", rockTiling);
        }

        // Setup atmospheric sky
        if (skyController != null)
        {
            skyController.SetPlanetRadius(radius);
            if (sunLight != null)
            {
                skyController.SyncWithSunLight(sunLight);
            }
            Debug.Log("setup sky");
        }

        /**Mesh mesh = new Mesh();
        mesh.SetVertices(meshVertices);
        mesh.SetTriangles(meshTriangles, 0);
        mesh.RecalculateNormals();
        GetComponent<MeshFilter>().mesh = mesh;**/
        Debug.Log("generated sphere");
    }

    void OnRenderObject() { 
        if (terrainMaterial != null)
        {
            terrainMaterial.SetPass(0);
            Graphics.DrawProceduralNow(MeshTopology.Triangles, faceCount * 3);
        }
    }

    int frameNum = 0;
    void Update() {
        //if (false) {
        //if (frameNum == 0) {
        if (frameNum % framesBetweenUpdate == 0) {
            if (terrainMaterial != null)
            {
                terrainMaterial.SetVector("_CameraPos", Camera.main.transform.position);
                if (sunLight != null)
                {
                    terrainMaterial.SetVector("_SunDirection", -sunLight.transform.forward);
                }
            }

            int determineSubdivisionsKernel = determineSubdivisionsShader.FindKernel("CSMain");
            int subdivideFacesKernel = subdivideFacesShader.FindKernel("CSMain");
            int subdivideEdgesKernel = subdivideEdgesShader.FindKernel("CSMain");

            int outputKernel = outputShader.FindKernel("CSMain");

            //int lod = getLOD();
            int lod = maxLOD;
            
            determineSubdivisionsShader.SetVector("_CamPos", Camera.main.transform.position);
            determineSubdivisionsShader.SetVector("_CamDir", Camera.main.transform.forward);

            // set camera frustum planes
            Plane[] frustumPlanes = GeometryUtility.CalculateFrustumPlanes(Camera.main);
            Vector4[] shaderPlanes = new Vector4[6];

            for (int i = 0; i < 6; i++)
            {
                Vector3 n = frustumPlanes[i].normal;
                float d = frustumPlanes[i].distance;
                shaderPlanes[i] = new Vector4(n.x, n.y, n.z, d);
            }

            determineSubdivisionsShader.SetVectorArray("_FrustumPlanes", shaderPlanes);

            int faceDispatchCount = baseFaceDispatchCount;
            int edgeDispatchCount = baseEdgeDispatchCount;
            int vertexDispatchCount = baseVertexDispatchCount;
            faceCount = baseFaceCount;
            edgeCount = baseEdgeCount;
            vertexCount = baseVertexCount;

            //if (true) {
            if (lod == 0) {
                outputShader.SetBuffer(outputKernel, "inputVertices", baseVertexBuffer);
                outputShader.SetBuffer(outputKernel, "inputTriangles", baseTriangleBuffer);
            }
            else {
                int vertexKernel = initializeBuffersShader.FindKernel("VertexMain");
                int edgeKernel = initializeBuffersShader.FindKernel("EdgeMain");
                int triangleKernel = initializeBuffersShader.FindKernel("TriangleMain");

                initializeBuffersShader.Dispatch(vertexKernel, baseVertexDispatchCount, 1, 1);
                initializeBuffersShader.Dispatch(edgeKernel, baseEdgeDispatchCount, 1, 1);
                initializeBuffersShader.Dispatch(triangleKernel, baseFaceDispatchCount, 1, 1);

                for (int i = 0; i < lod; i++) {
                    float maxDistance = calcMaxDistance(i + 1);

                    determineSubdivisionsShader.SetFloat("_MaxDistance", maxDistance);
                    determineSubdivisionsShader.SetInt("_NumInputTriangles", faceCount);

                    determineSubdivisionsShader.Dispatch(determineSubdivisionsKernel, faceDispatchCount, 1, 1);

                    ComputeBuffer counterBuffer = new ComputeBuffer(3, sizeof(uint), ComputeBufferType.Raw);
                    uint[] count = new uint[] { (uint) vertexCount, (uint) faceCount, (uint) edgeCount };
                    counterBuffer.SetData(count);
                    subdivideEdgesShader.SetBuffer(subdivideEdgesKernel, "_Counter", counterBuffer);
                    subdivideEdgesShader.SetInt("_NumInputEdges", edgeCount);
                    subdivideEdgesShader.SetInt("_LOD", i);
                    subdivideEdgesShader.Dispatch(subdivideEdgesKernel, edgeDispatchCount, 1, 1);

                    subdivideFacesShader.SetBuffer(subdivideFacesKernel, "_Counter", counterBuffer);
                    subdivideFacesShader.SetInt("_NumInputTriangles", faceCount);
                    subdivideFacesShader.Dispatch(subdivideFacesKernel, faceDispatchCount, 1, 1);

                    counterBuffer.GetData(count);
                    vertexCount = (int) count[0];
                    faceCount = (int) count[1];
                    edgeCount = (int) count[2];
                    vertexDispatchCount = Mathf.CeilToInt((float) vertexCount / 64);
                    faceDispatchCount = Mathf.CeilToInt((float) faceCount / 64);
                    edgeDispatchCount = Mathf.CeilToInt((float) edgeCount / 64);

                    counterBuffer.Release();
                }
                outputShader.SetBuffer(outputKernel, "inputVertices", vertexBuffer);
                outputShader.SetBuffer(outputKernel, "inputTriangles", triangleBuffer);
            }

            outputShader.SetInt("_NumInputTriangles", faceCount);
            outputShader.Dispatch(outputKernel, faceDispatchCount, 1, 1);
        }
        
        frameNum++;
        
    }

    void OnDestroy() {
        baseVertexBuffer?.Release();
        baseEdgeBuffer?.Release();
        baseTriangleBuffer?.Release();
        vertexBuffer?.Release();
        triangleBuffer?.Release();
        edgeBuffer?.Release();
        triangleColors?.Release();
        terrainVerticesBuffer?.Release();
        terrainNormalsBuffer?.Release();
        terrainTypesBuffer?.Release();
    }

    void GeneratePoissonPointsOnSphere(List<Vertex3> points, List<Vertex> meshVertices, Dictionary<Vector3, int> vertexIndexMap) {
        // Use spatial grid for faster distance checking
        float cellSize = minDistance * 0.707f; // sqrt(2)/2 for diagonal distance
        Dictionary<Vector3Int, List<Vector3>> spatialGrid = new Dictionary<Vector3Int, List<Vector3>>();
        
        int attempts = 0;
        int maxAttempts = numSamples * 10;

        int index = 0;
        while (points.Count < numSamples && attempts < maxAttempts)
        {
            Vector3 candidate = UnityEngine.Random.onUnitSphere * radius;

            bool isValid = true;
            
            // Check only nearby cells in spatial grid
            Vector3Int candidateCell = new Vector3Int(
                Mathf.FloorToInt(candidate.x / cellSize),
                Mathf.FloorToInt(candidate.y / cellSize),
                Mathf.FloorToInt(candidate.z / cellSize)
            );
            
            // Check candidate cell and adjacent cells
            for (int dx = -1; dx <= 1; dx++) {
                for (int dy = -1; dy <= 1; dy++) {
                    for (int dz = -1; dz <= 1; dz++) {
                        Vector3Int checkCell = candidateCell + new Vector3Int(dx, dy, dz);
                        if (spatialGrid.TryGetValue(checkCell, out var cellPoints)) {
                            foreach (var p in cellPoints) {
                                if (Vector3.Distance(candidate, p) < minDistance) {
                                    isValid = false;
                                    goto distanceCheckComplete;
                                }
                            }
                        }
                    }
                }
            }
            
            distanceCheckComplete:
            if (isValid) {
                points.Add(new Vertex3(candidate));
                
                // Add to spatial grid
                if (!spatialGrid.ContainsKey(candidateCell)) {
                    spatialGrid[candidateCell] = new List<Vector3>();
                }
                spatialGrid[candidateCell].Add(candidate);
                
                float c = getElevation(candidate);
                meshVertices.Add(new Vertex {
                    position = new float3(candidate[0], candidate[1], candidate[2]),
                    faces0 = new uint3(uint.MaxValue, uint.MaxValue, uint.MaxValue),
                    faces1 = new uint3(uint.MaxValue, uint.MaxValue, uint.MaxValue),
                    type = (uint) (isLand(candidate) ? 1 : 3),
                    id = (uint) points.Count,
                    c = c,
                    a = SampleEquirect(candidate, ageMap).r,
                    w = SampleEquirect(candidate, humidityMap).r,
                    p = SampleEquirect(candidate, plateauMap).r,
                    b = SampleEquirect(candidate, hillMap).r,
                });
                vertexIndexMap[candidate] = index;
                index++;
            }
            attempts++;
        }

        Debug.Log($"Generated {points.Count} points.");
    }

    Color SampleEquirect(Vector3 dir, Texture2D map) {
        dir.Normalize();
        float theta = Mathf.Atan2(dir.z, dir.x);
        float phi = Mathf.Acos(dir.y);

        float u = (theta + Mathf.PI) / (2 * Mathf.PI);
        float v = 1 - phi / Mathf.PI;

        return map.GetPixelBilinear(u, v);
    }

    float getElevation(Vector3 dir) {
        float alpha = SampleEquirect(dir, elevationMap).r;
        return maxElevation;
        return alpha * maxElevation + (1 - alpha) * minElevation;
    }

    bool isLand(Vector3 dir) {
        return true;
        return SampleEquirect(dir, terrainMap) == Color.black;
    }

    int getLOD() {
        // get minimum distance from camera to planet
        Vector3 camPos = Camera.main.transform.position;

        if (camPos.magnitude < radius + maxElevation) return maxLOD;

        Vector3[] viewportSamples = new Vector3[]
        {
            new Vector3(0.5f, 0.5f, 1f), // center
            new Vector3(0f, 0f, 1f),     // bottom-left
            new Vector3(1f, 0f, 1f),     // bottom-right
            new Vector3(0f, 1f, 1f),     // top-left
            new Vector3(1f, 1f, 1f)      // top-right
        };

        float minDist = float.MaxValue;

        foreach (Vector3 vp in viewportSamples)
        {
            Ray ray = Camera.main.ViewportPointToRay(vp);
            float dist = RayIntersectSphere(ray.origin, ray.direction.normalized);

            if (dist < minDist)
                minDist = dist;
        }
        
        if (minDist == float.MaxValue) return 0;

        return (int) Mathf.Clamp(Mathf.Log(zeroLOD / minDist, 2), 1, maxLOD);
    }

    float RayIntersectSphere(Vector3 rayOrigin, Vector3 rayDir)
    {
        Vector3 L = -rayOrigin;
        float tca = Vector3.Dot(L, rayDir);

        float d2 = L.sqrMagnitude - tca * tca;
        float r2 = (radius + maxElevation) * (radius + maxElevation);

        if (d2 > r2)
            return float.MaxValue;

        float thc = Mathf.Sqrt(r2 - d2);
        float t0 = tca - thc;
        float t1 = tca + thc;

        if (t1 < 0)
            return float.MaxValue;

        if (t0 < 0)
            return t1;

        return t0;
    }

    float calcMaxDistance(int LOD) {
        return 4.0f * Mathf.Sqrt(Mathf.Pow(minDistance / Mathf.Pow(2.0f, LOD), 2f) + Mathf.Pow(zeroLOD / Mathf.Pow(2.0f, LOD), 2f));
    }

    bool IsPointInCameraVerticalFOV(Vector3 cameraPosition, Vector3 cameraDirection, float verticalFOVDeg, Vector3 point)
    {
        Vector3 toPoint = point - cameraPosition;
        float angleToPoint = Vector3.Angle(cameraDirection.normalized, toPoint.normalized);

        return angleToPoint <= verticalFOVDeg / 2f;
    }
}

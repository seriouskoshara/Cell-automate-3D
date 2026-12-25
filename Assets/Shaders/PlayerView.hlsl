#ifndef CELL_PLAYER_VIEW
#define CELL_PLAYER_VIEW

// Чанки отсекаются до отправки на GPU. Остальная геометрия может
// пересекать ту же горизонтальную плоскость. Нулевой вектор отключает срез.
float4 _PlayerViewPlane;

void PlayerViewClip(float y)
{
    clip(_PlayerViewPlane.w + y * _PlayerViewPlane.y + .0001);
}

void PlayerViewDepth(float4 screen)
{
    if (_PlayerViewPlane.y == 0) return;
    float depth = screen.z;
    #if !UNITY_REVERSED_Z
        depth = lerp(UNITY_NEAR_CLIP_VALUE,1,depth);
    #endif
    PlayerViewClip(ComputeWorldSpacePosition(GetNormalizedScreenSpaceUV(screen),depth,UNITY_MATRIX_I_VP).y);
}
#endif

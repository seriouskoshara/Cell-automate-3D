using UnityEngine;

[System.Serializable]
public sealed class BloodSettings
{
    public bool enabled=true;
    [Range(0,4)] public float impact=1;
    [Range(0,4)] public float fatal=1;
    [Range(0,4)] public float sever=1;
    [Range(0,4)] public float severVolume=1.5f;
    [Range(0,50)] public int woundRate=16;
    [Range(0,50)] public int limbRate=7;
    [Range(0,20)] public float woundSeconds=5;
    [Range(0,50)] public int corpseRate=10;
    [Range(0,30)] public float corpseSeconds=8;
    [Range(0,.5f)] public float splashVolume=.0625f;
    [Range(0,.5f)] public float dripVolume=.0625f;
    [Range(0,24)] public float poolVolume=6;
}

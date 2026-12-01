using System.Numerics;

namespace FractalExplorerWPF.Core.Rendering3D;

/// <summary>Graph inspection uses a fixed orbit target and a stable world-up, without surface probes.</summary>
public static class ForceGraphCamera
{
    public const double DegreesPerPixel = .25;
    public static Fractal3DPose Orbit(Fractal3DPose pose, double horizontalDegrees, double verticalDegrees)
    {
        var (yaw,pitch,_) = Fractal3DCamera.Angles(pose.Orientation);
        return pose with { Orientation=Fractal3DCamera.Orientation(yaw-horizontalDegrees,Math.Clamp(pitch+verticalDegrees,-89,89),0) };
    }
    public static Fractal3DPose Pan(Fractal3DPose pose, double dx, double dy, double fieldOfView, double height)
    {
        float unit=(float)Fractal3DCamera.WorldUnitsPerPixel(pose.Distance,fieldOfView,height);
        return pose with { Target=pose.Target+(pose.Up*(float)dy-pose.Right*(float)dx)*unit };
    }
    public static double ZoomDistance(double plannedDistance, int notches, double wheelStep, double vertexRadius) =>
        Math.Clamp(plannedDistance/Math.Pow(wheelStep,notches),Math.Max(.02,vertexRadius*2),Fractal3DCamera.MaxDistance);
}

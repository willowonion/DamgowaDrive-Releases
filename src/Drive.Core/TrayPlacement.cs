namespace Drive.Core;

public enum TrayEdge { Bottom, Top, Left, Right }

public static class TrayPlacement
{
    // Logical units include the transparent margin. The visible surface is 318 DIPs wide.
    public const int Width = 336;
    public const int Gutter = 9;
    public const int MaxHeight = 364;
    public static int Height(int rows,int approvals) =>
        Math.Clamp(86 + Math.Clamp(rows,1,6)*50 + Math.Clamp(approvals,0,6)*32,136,MaxHeight);

    public static TrayEdge Edge(int leftInset,int topInset,int rightInset,int bottomInset)
    {
        int largest = Math.Max(Math.Max(topInset,bottomInset),Math.Max(leftInset,rightInset));
        if (largest <= 0 || bottomInset == largest) return TrayEdge.Bottom;
        if (topInset == largest) return TrayEdge.Top;
        return leftInset == largest ? TrayEdge.Left : TrayEdge.Right;
    }

    // Anchor to the work area's notification corner, including when Windows hides
    // the icon in an overflow popup or the pointer has moved away since the click.
    public static (int X,int Y) Anchor(int left,int top,int width,int height,
        int panelWidth,int panelHeight,TrayEdge edge)
    {
        int x=edge == TrayEdge.Left ? left : left+Math.Max(0,width-panelWidth);
        int y=edge == TrayEdge.Top ? top : top+Math.Max(0,height-panelHeight);
        return (x,y);
    }
}

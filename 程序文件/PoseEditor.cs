using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

internal sealed partial class DesktopPet
{
    private static string[] Coordinates(List<Point> points)
    {
        return points.Select(p=>String.Format(CultureInfo.InvariantCulture,"{0:R} {1:R}",p.X,p.Y)).ToArray();
    }

    private string[] MarkArms(string file)
    {
        var bitmap=new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption=BitmapCacheOption.OnLoad;
        bitmap.UriSource=new Uri(file,UriKind.Absolute);
        bitmap.EndInit();
        var area=SystemParameters.WorkArea;
        double scale=Math.Min(Math.Min(670,area.Width-90)/bitmap.PixelWidth,
                              Math.Min(640,area.Height-226)/bitmap.PixelHeight);
        double w=bitmap.PixelWidth*scale,h=bitmap.PixelHeight*scale;
        var board=new Canvas {Width=w,Height=h,Background=new ImageBrush(bitmap) {Stretch=Stretch.Fill},
            Cursor=System.Windows.Input.Cursors.Cross,HorizontalAlignment=HorizontalAlignment.Center,ClipToBounds=true};
        var dialog=new Window {Title="校准双臂",Owner=panel.IsVisible?panel:petWindow.IsVisible?petWindow:null,
            SizeToContent=SizeToContent.WidthAndHeight,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=panel.IsVisible?WindowStartupLocation.CenterOwner:WindowStartupLocation.CenterScreen,Background=Background};
        var group=new StackPanel {MinWidth=390,Margin=new Thickness(18)};
        dialog.Content=group;
        var step=Label("",17,Ink);
        group.Children.Add(step);
        var hint=Label("按画面左右标记。点在关节中心，右键撤销。",13,Muted);
        hint.Margin=new Thickness(0,5,0,12);
        group.Children.Add(hint);
        group.Children.Add(new Border {Background=PetCanvas.Paint(219,229,240),CornerRadius=new CornerRadius(8),Child=board});
        var points=new List<Point>();
        var bar=new System.Windows.Controls.Primitives.UniformGrid {Rows=1,Columns=3,Margin=new Thickness(0,14,0,0)};
        group.Children.Add(bar);
        Action draw=null;
        var undo=MakeButton("撤销上一步",delegate {
            if(points.Count>0) points.RemoveAt(points.Count-1);
            draw();
        },false);
        var cancel=MakeButton("取消",delegate { dialog.Close(); },false);
        cancel.IsCancel=true;
        var apply=MakeButton("应用并更新皮肤",delegate { dialog.DialogResult=true; },true);
        apply.IsDefault=true;
        bar.Children.Add(cancel); bar.Children.Add(undo); bar.Children.Add(apply);
        draw=delegate {
            int count=points.Count;
            apply.IsEnabled=count==6;
            undo.IsEnabled=count>0;
            step.Text=count==6?"已标好双臂，确认两侧连线沿着手臂":
                String.Format("{0} / 6    点击画面{1}侧的{2}",count+1,count<3?"左":"右",new[]{"肩膀","手肘","手腕"}[count%3]);
            board.Children.Clear();
            for(int i=0;i<count;i++)
            {
                Brush color=i<3?Accent:PetCanvas.Paint(203,78,18);
                double x=points[i].X*w,y=points[i].Y*h;
                if(i%3!=0) board.Children.Add(new Line {X1=points[i-1].X*w,Y1=points[i-1].Y*h,
                    X2=x,Y2=y,Stroke=color,StrokeThickness=3});
                var dot=new Ellipse {Width=14,Height=14,Fill=color,Stroke=White,StrokeThickness=2};
                Canvas.SetLeft(dot,x-7); Canvas.SetTop(dot,y-7); board.Children.Add(dot);
            }
        };
        board.MouseLeftButtonDown+=delegate(object sender,System.Windows.Input.MouseButtonEventArgs e) {
            if(points.Count>=6 || e.ClickCount>1) return;
            Point p=e.GetPosition(board);
            points.Add(new Point(p.X/w,p.Y/h));
            draw();
        };
        board.MouseRightButtonDown+=delegate { if(undo.IsEnabled) undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); };
        draw();
        return dialog.ShowDialog()==true?Coordinates(points):null;
    }
}

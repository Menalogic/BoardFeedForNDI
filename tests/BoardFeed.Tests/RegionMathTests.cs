using System.Drawing;
using Xunit;

namespace BoardFeed.Tests;

public class RegionMathTests
{
    private static readonly Size Screen = new(1920, 1080);

    [Fact]
    public void A_window_that_shrank_inside_the_part_is_not_lost()
    {
        // part chosen at the top left; the window then got smaller than the part
        Assert.False(RegionMath.IsLost(new Rectangle(0, 0, 800, 400), new Size(500, 300)));
        Assert.Equal((new Rectangle(0, 0, 500, 300), true), RegionMath.Use(new Rectangle(0, 0, 800, 400), new Size(500, 300)));
    }

    [Fact]
    public void A_part_left_outside_the_window_is_lost()
    {
        Assert.True(RegionMath.IsLost(new Rectangle(600, 0, 200, 100), new Size(500, 300)));
        Assert.True(RegionMath.IsLost(new Rectangle(490, 0, 200, 100), new Size(500, 300)));   // only 10 px left
    }

    [Fact]
    public void No_region_means_all_of_it() =>
        Assert.Equal((new Rectangle(0, 0, 1920, 1080), false), RegionMath.Use(null, Screen));

    [Fact]
    public void A_region_inside_is_used_as_is() =>
        Assert.Equal((new Rectangle(100, 50, 792, 384), false), RegionMath.Use(new Rectangle(100, 50, 792, 384), Screen));

    [Fact]
    public void A_region_that_sticks_out_is_trimmed_and_flagged() =>
        Assert.Equal((new Rectangle(1800, 1000, 120, 80), true), RegionMath.Use(new Rectangle(1800, 1000, 400, 300), Screen));

    [Fact]
    public void A_region_almost_entirely_outside_falls_back_to_all_of_it() =>
        Assert.Equal((new Rectangle(0, 0, 1920, 1080), true), RegionMath.Use(new Rectangle(1910, 0, 400, 300), Screen));

    [Fact]
    public void Dragging_with_the_boards_shape_keeps_it()
    {
        var r = RegionMath.Drag(new Point(100, 100), new Point(500, 150), 396.0 / 192, Screen);
        Assert.Equal(100, r.X);
        Assert.Equal(100, r.Y);
        Assert.Equal(400, r.Width);
        Assert.Equal(194, r.Height);   // 400 / 2.0625 = 193.9
    }

    [Fact]
    public void Dragging_up_and_left_works_too()
    {
        var r = RegionMath.Drag(new Point(500, 500), new Point(100, 300), null, Screen);
        Assert.Equal(new Rectangle(100, 300, 400, 200), r);
    }

    [Fact]
    public void Dragging_past_the_edge_stays_inside_and_keeps_the_shape()
    {
        var r = RegionMath.Drag(new Point(1800, 900), new Point(3000, 1500), 2.0, Screen);
        Assert.True(r.Right <= 1920 && r.Bottom <= 1080);
        Assert.Equal(2.0, (double)r.Width / r.Height, 1);
    }

    [Fact]
    public void Switching_the_shape_on_fits_inside_and_centres()
    {
        var r = RegionMath.ToAspect(new Rectangle(0, 0, 1000, 1000), 2.0, Screen);
        Assert.Equal(new Rectangle(0, 250, 1000, 500), r);
    }

    [Fact]
    public void Moving_stops_at_the_edges()
    {
        Assert.Equal(new Rectangle(0, 0, 400, 200), RegionMath.Move(new Rectangle(10, 10, 400, 200), -50, -50, Screen));
        Assert.Equal(new Rectangle(1520, 880, 400, 200), RegionMath.Move(new Rectangle(1500, 870, 400, 200), 100, 100, Screen));
    }
}

public class RegionResizeTests
{
    private static readonly Size Screen = new(1920, 1080);
    private const double Board = 2.0;   // a 2:1 board, to keep the numbers simple

    [Fact]
    public void Dragging_the_right_edge_keeps_the_left_edge_and_the_shape()
    {
        var r = RegionMath.ResizeEdge(new Rectangle(100, 100, 400, 200), RegionMath.Edge.Right, new Point(700, 0), Board, Screen);
        Assert.Equal(100, r.Left);
        Assert.Equal(600, r.Width);
        Assert.Equal(300, r.Height);
        Assert.Equal(200, r.Top + r.Height / 2);   // still centred on the old middle (y = 200)
    }

    [Fact]
    public void Dragging_the_top_edge_keeps_the_bottom_and_the_shape()
    {
        var r = RegionMath.ResizeEdge(new Rectangle(400, 400, 400, 200), RegionMath.Edge.Top, new Point(0, 300), Board, Screen);
        Assert.Equal(600, r.Bottom);
        Assert.Equal(300, r.Height);
        Assert.Equal(600, r.Width);
        Assert.Equal(600, r.Left + r.Width / 2);
    }

    [Fact]
    public void Without_the_shape_an_edge_moves_alone()
    {
        var r = RegionMath.ResizeEdge(new Rectangle(100, 100, 400, 200), RegionMath.Edge.Bottom, new Point(0, 500), null, Screen);
        Assert.Equal(new Rectangle(100, 100, 400, 400), r);
    }

    [Fact]
    public void An_edge_stops_growing_at_the_screen_edge_and_keeps_the_shape()
    {
        var r = RegionMath.ResizeEdge(new Rectangle(0, 0, 400, 200), RegionMath.Edge.Right, new Point(5000, 0), Board, Screen);
        Assert.True(r.Right <= 1920 && r.Bottom <= 1080 && r.Left >= 0 && r.Top >= 0);
        Assert.Equal(2.0, (double)r.Width / r.Height, 1);
    }

    [Fact]
    public void The_wheel_grows_and_shrinks_around_the_middle()
    {
        var bigger = RegionMath.Scale(new Rectangle(800, 400, 400, 200), 1.5, Board, Screen);
        Assert.Equal(new Rectangle(700, 350, 600, 300), bigger);
        var smaller = RegionMath.Scale(new Rectangle(800, 400, 400, 200), 0.5, Board, Screen);
        Assert.Equal(new Rectangle(900, 450, 200, 100), smaller);
    }

    [Fact]
    public void The_wheel_stays_inside_and_above_the_minimum()
    {
        var huge = RegionMath.Scale(new Rectangle(1500, 800, 400, 200), 10, Board, Screen);
        Assert.True(huge.Left >= 0 && huge.Top >= 0 && huge.Right <= 1920 && huge.Bottom <= 1080);
        var tiny = RegionMath.Scale(new Rectangle(800, 400, 40, 20), 0.01, Board, Screen);
        Assert.True(tiny.Width >= RegionMath.MinimumSize && tiny.Height >= RegionMath.MinimumSize);
    }
}

public class RegionPickerTests
{
    [Fact]   // builds the picker on a test picture; set BOARDFEED_PICKER_PNG to also save how it looks
    public void Picker_opens_on_a_picture_and_starts_with_the_boards_shape()
    {
        Exception? failure = null;
        var t = new Thread(() =>
        {
            try
            {
                using var picture = new Bitmap(1920, 1080);
                using (var g = Graphics.FromImage(picture))
                {
                    g.Clear(Color.FromArgb(0, 0, 160));
                    g.FillEllipse(Brushes.White, 660, 240, 600, 600);
                    g.FillRectangle(Brushes.Red, 0, 0, 1920, 40);
                }
                using var picker = new RegionPicker(picture, null, new Size(396, 192), "Test picture");
                picker.CreateControl();
                picker.PerformLayout();
                if (Environment.GetEnvironmentVariable("BOARDFEED_PICKER_PNG") is { Length: > 0 } path)
                {
                    picker.Show();
                    Application.DoEvents();
                    using var shot = new Bitmap(picker.Width, picker.Height);
                    picker.DrawToBitmap(shot, new Rectangle(Point.Empty, picker.Size));
                    shot.Save(path);
                    picker.Close();
                }
                Assert.Null(picker.ChosenPart);   // nothing chosen until "Use this part"
            }
            catch (Exception ex) { failure = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        Assert.Null(failure);
    }
}

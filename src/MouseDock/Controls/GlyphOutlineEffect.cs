using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace MouseDock.Controls;

internal sealed class GlyphOutlineEffect : ShaderEffect
{
    private static readonly PixelShader Shader = new()
    {
        UriSource = new Uri("pack://application:,,,/MouseDock;component/Controls/GlyphOutlineEffect.ps", UriKind.Absolute)
    };

    private static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty("Input", typeof(GlyphOutlineEffect), 0, SamplingMode.Bilinear);

    private static readonly DependencyProperty OutlineColorProperty = DependencyProperty.Register(
        nameof(OutlineColor), typeof(Color), typeof(GlyphOutlineEffect),
        new UIPropertyMetadata(Colors.Black, PixelShaderConstantCallback(0)));

    internal Color OutlineColor => (Color)GetValue(OutlineColorProperty);

    internal GlyphOutlineEffect(Color color)
    {
        PixelShader = Shader;
        DdxUvDdyUvRegisterIndex = 1;
        PaddingLeft = PaddingRight = PaddingTop = PaddingBottom = 2;
        SetValue(OutlineColorProperty, color);
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(OutlineColorProperty);
        Freeze();
    }
}

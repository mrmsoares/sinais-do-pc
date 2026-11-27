using System;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using SinaisDoPC.Core.Storage;

namespace SinaisDoPC.App
{
    /// <summary>Paleta e estilos do tema escuro.</summary>
    public static class Theme
    {
        public static readonly Color Bg0 = C("#0A0E15");
        public static readonly Color Bg1 = C("#111723");
        public static readonly Color Bg2 = C("#171F2E");
        public static readonly Color Bg3 = C("#1E2839");
        public static readonly Color LineC = C("#253043");
        public static readonly Color TextC = C("#E7ECF4");
        public static readonly Color Text2C = C("#9DA8BB");
        public static readonly Color Text3C = C("#677289");
        public static readonly Color AccentC = C("#2DD4BF");
        public static readonly Color Accent2C = C("#A3E635");
        public static readonly Color BlueC = C("#60A5FA");
        public static readonly Color VioletC = C("#A78BFA");
        public static readonly Color PinkC = C("#F472B6");
        public static readonly Color GreenC = C("#22C55E");
        public static readonly Color YellowC = C("#EAB308");
        public static readonly Color OrangeC = C("#F97316");
        public static readonly Color RedC = C("#EF4444");
        public static readonly Color GrayC = C("#6B7280");

        public static readonly Brush BgBrush = B(Bg0), Card = B(Bg1), Card2 = B(Bg2), Card3 = B(Bg3), Line = B(LineC);
        public static readonly Brush Text = B(TextC), Text2 = B(Text2C), Text3 = B(Text3C);
        public static readonly Brush Accent = B(AccentC), Accent2 = B(Accent2C), Blue = B(BlueC), Violet = B(VioletC);
        public static readonly Brush Green = B(GreenC), Yellow = B(YellowC), Orange = B(OrangeC), Red = B(RedC), Gray = B(GrayC);

        public static readonly FontFamily Font = new FontFamily("Segoe UI Variable Text, Segoe UI");
        public static readonly FontFamily FontDisplay = new FontFamily("Segoe UI Variable Display, Segoe UI");
        public static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas");

        public static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        public static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        public static SolidColorBrush B(Color c, byte alpha) => B(Color.FromArgb(alpha, c.R, c.G, c.B));

        public static Color RiskColor(Risk r) => r switch
        {
            Risk.Verde => GreenC,
            Risk.Amarelo => YellowC,
            Risk.Laranja => OrangeC,
            Risk.Vermelho => RedC,
            _ => GrayC,
        };
        public static Brush RiskBrush(Risk r) => B(RiskColor(r));

        static readonly Color[] CategoryPalette =
        {
            C("#60A5FA"), C("#2DD4BF"), C("#A78BFA"), C("#F472B6"), C("#FBBF24"), C("#34D399"), C("#F87171"), C("#38BDF8"),
            C("#C084FC"), C("#FB923C"), C("#A3E635"), C("#E879F9"), C("#22D3EE"), C("#FCA5A5"), C("#93C5FD"), C("#FDE047"), C("#94A3B8"),
        };
        public static Color CategoryColor(Category c) => c == Category.Desconhecido ? GrayC : CategoryPalette[(int)c % CategoryPalette.Length];

        /// <summary>Cor do uso de CPU no ícone da bandeja: verde até 50%, amarelo até 80%, vermelho acima.</summary>
        public static Color UsageColor(double pct) => pct > 80 ? RedC : pct > 50 ? YellowC : GreenC;

        public static void Install(Application app)
        {
            var dict = (ResourceDictionary)XamlReader.Parse(Xaml);
            app.Resources.MergedDictionaries.Add(dict);
        }

        const string Xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <SolidColorBrush x:Key='BgBrush' Color='#0A0E15'/>
  <SolidColorBrush x:Key='CardBrush' Color='#111723'/>
  <SolidColorBrush x:Key='Card2Brush' Color='#171F2E'/>
  <SolidColorBrush x:Key='Card3Brush' Color='#1E2839'/>
  <SolidColorBrush x:Key='LineBrush' Color='#253043'/>
  <SolidColorBrush x:Key='TextBrush' Color='#E7ECF4'/>
  <SolidColorBrush x:Key='Text2Brush' Color='#9DA8BB'/>
  <SolidColorBrush x:Key='Text3Brush' Color='#677289'/>
  <SolidColorBrush x:Key='AccentBrush' Color='#2DD4BF'/>

  <Style TargetType='ToolTip'>
    <Setter Property='Foreground' Value='#E7ECF4'/>
    <Setter Property='FontSize' Value='12'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ToolTip'>
          <Border Background='#1E2839' BorderBrush='#33405A' BorderThickness='1' CornerRadius='8' Padding='10,7' MaxWidth='420'>
            <ContentPresenter TextBlock.Foreground='#E7ECF4'/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key='Btn' TargetType='Button'>
    <Setter Property='Foreground' Value='#E7ECF4'/>
    <Setter Property='Background' Value='#1E2839'/>
    <Setter Property='BorderBrush' Value='#2C384D'/>
    <Setter Property='Padding' Value='14,7'/>
    <Setter Property='FontSize' Value='13'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='8' Padding='{TemplateBinding Padding}'>
            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#273349'/></Trigger>
            <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='#2E3B54'/></Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#2DD4BF'/></Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.42'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key='BtnPrimary' TargetType='Button' BasedOn='{StaticResource Btn}'>
    <Setter Property='Foreground' Value='#04201C'/>
    <Setter Property='Background' Value='#2DD4BF'/>
    <Setter Property='BorderBrush' Value='#2DD4BF'/>
    <Setter Property='FontWeight' Value='SemiBold'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='8' Padding='{TemplateBinding Padding}'>
            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#5EEAD4'/></Trigger>
            <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='#14B8A6'/></Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key='BtnDanger' TargetType='Button' BasedOn='{StaticResource Btn}'>
    <Setter Property='Foreground' Value='#FFFFFF'/>
    <Setter Property='Background' Value='#B91C1C'/>
    <Setter Property='BorderBrush' Value='#DC2626'/>
    <Setter Property='FontWeight' Value='SemiBold'/>
  </Style>

  <Style x:Key='BtnGhost' TargetType='Button' BasedOn='{StaticResource Btn}'>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='BorderBrush' Value='Transparent'/>
    <Setter Property='Foreground' Value='#9DA8BB'/>
    <Setter Property='Padding' Value='8,5'/>
  </Style>

  <Style x:Key='Nav' TargetType='RadioButton'>
    <Setter Property='Foreground' Value='#9DA8BB'/>
    <Setter Property='FontSize' Value='13.5'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='RadioButton'>
          <Border x:Name='b' Background='Transparent' CornerRadius='9' Padding='12,9' Margin='0,1'>
            <Grid>
              <Border x:Name='bar' Width='3' HorizontalAlignment='Left' Margin='-12,2,0,2' CornerRadius='2' Background='#2DD4BF' Visibility='Collapsed'/>
              <ContentPresenter/>
            </Grid>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#151D2B'/><Setter Property='Foreground' Value='#E7ECF4'/></Trigger>
            <Trigger Property='IsChecked' Value='True'><Setter TargetName='b' Property='Background' Value='#1A2435'/><Setter Property='Foreground' Value='#E7ECF4'/><Setter TargetName='bar' Property='Visibility' Value='Visible'/></Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='Background' Value='#1A2435'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key='Pill' TargetType='RadioButton'>
    <Setter Property='Foreground' Value='#9DA8BB'/>
    <Setter Property='FontSize' Value='12.5'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='RadioButton'>
          <Border x:Name='b' Background='#151D2B' BorderBrush='#253043' BorderThickness='1' CornerRadius='14' Padding='12,5' Margin='0,0,6,6'>
            <ContentPresenter HorizontalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#3A4862'/></Trigger>
            <Trigger Property='IsChecked' Value='True'><Setter TargetName='b' Property='Background' Value='#123B37'/><Setter TargetName='b' Property='BorderBrush' Value='#2DD4BF'/><Setter Property='Foreground' Value='#E7ECF4'/></Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#2DD4BF'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='CheckBox'>
    <Setter Property='Foreground' Value='#E7ECF4'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='CheckBox'>
          <StackPanel Orientation='Horizontal' Background='Transparent'>
            <Border x:Name='box' Width='18' Height='18' CornerRadius='5' BorderThickness='1.5' BorderBrush='#3A4862' Background='#111723' VerticalAlignment='Center'>
              <Path x:Name='tick' Data='M3.5,9 L7.5,13 L14.5,5' Stroke='#04201C' StrokeThickness='2.2' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Collapsed'/>
            </Border>
            <ContentPresenter Margin='9,0,0,0' VerticalAlignment='Center'/>
          </StackPanel>
          <ControlTemplate.Triggers>
            <Trigger Property='IsChecked' Value='True'><Setter TargetName='box' Property='Background' Value='#2DD4BF'/><Setter TargetName='box' Property='BorderBrush' Value='#2DD4BF'/><Setter TargetName='tick' Property='Visibility' Value='Visible'/></Trigger>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='#5EEAD4'/></Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='#5EEAD4'/></Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.45'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key='Switch' TargetType='CheckBox'>
    <Setter Property='Foreground' Value='#E7ECF4'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='CheckBox'>
          <StackPanel Orientation='Horizontal' Background='Transparent'>
            <Border x:Name='track' Width='38' Height='22' CornerRadius='11' Background='#253043' VerticalAlignment='Center'>
              <Ellipse x:Name='knob' Width='16' Height='16' Fill='#9DA8BB' HorizontalAlignment='Left' Margin='3,0,0,0'/>
            </Border>
            <ContentPresenter Margin='10,0,0,0' VerticalAlignment='Center'/>
          </StackPanel>
          <ControlTemplate.Triggers>
            <Trigger Property='IsChecked' Value='True'><Setter TargetName='track' Property='Background' Value='#14B8A6'/><Setter TargetName='knob' Property='Fill' Value='#FFFFFF'/><Setter TargetName='knob' Property='HorizontalAlignment' Value='Right'/><Setter TargetName='knob' Property='Margin' Value='0,0,3,0'/></Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='track' Property='BorderBrush' Value='#5EEAD4'/><Setter TargetName='track' Property='BorderThickness' Value='1'/></Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.45'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='TextBox'>
    <Setter Property='Foreground' Value='#E7ECF4'/>
    <Setter Property='Background' Value='#0E131D'/>
    <Setter Property='BorderBrush' Value='#2C384D'/>
    <Setter Property='CaretBrush' Value='#2DD4BF'/>
    <Setter Property='SelectionBrush' Value='#2DD4BF'/>
    <Setter Property='Padding' Value='9,6'/>
    <Setter Property='FontSize' Value='13'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='TextBox'>
          <Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='8'>
            <ScrollViewer x:Name='PART_ContentHost' Margin='{TemplateBinding Padding}' VerticalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#2DD4BF'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='PasswordBox'>
    <Setter Property='Foreground' Value='#E7ECF4'/>
    <Setter Property='Background' Value='#0E131D'/>
    <Setter Property='BorderBrush' Value='#2C384D'/>
    <Setter Property='CaretBrush' Value='#2DD4BF'/>
    <Setter Property='Padding' Value='9,6'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='PasswordBox'>
          <Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='8'>
            <ScrollViewer x:Name='PART_ContentHost' Margin='{TemplateBinding Padding}' VerticalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#2DD4BF'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='10'/>
    <Setter Property='MinWidth' Value='10'/>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ScrollBar'>
          <Track x:Name='PART_Track' IsDirectionReversed='True'>
            <Track.Thumb>
              <Thumb>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'>
                    <Border x:Name='t' Background='#2C384D' CornerRadius='4' Margin='2'/>
                    <ControlTemplate.Triggers>
                      <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='t' Property='Background' Value='#3E4C66'/></Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <Trigger Property='Orientation' Value='Horizontal'>
        <Setter Property='Height' Value='10'/>
        <Setter Property='MinHeight' Value='10'/>
        <Setter Property='Width' Value='Auto'/>
        <Setter Property='Template'>
          <Setter.Value>
            <ControlTemplate TargetType='ScrollBar'>
              <Track x:Name='PART_Track' IsDirectionReversed='False'>
                <Track.Thumb>
                  <Thumb>
                    <Thumb.Template>
                      <ControlTemplate TargetType='Thumb'>
                        <Border Background='#2C384D' CornerRadius='4' Margin='2'/>
                      </ControlTemplate>
                    </Thumb.Template>
                  </Thumb>
                </Track.Thumb>
              </Track>
            </ControlTemplate>
          </Setter.Value>
        </Setter>
      </Trigger>
    </Style.Triggers>
  </Style>

  <Style TargetType='ContextMenu'>
    <Setter Property='Foreground' Value='#E7ECF4'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ContextMenu'>
          <Border Background='#171F2E' BorderBrush='#2C384D' BorderThickness='1' CornerRadius='8' Padding='4'>
            <StackPanel IsItemsHost='True'/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='MenuItem'>
    <Setter Property='Foreground' Value='#E7ECF4'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='MenuItem'>
          <Border x:Name='b' Background='Transparent' CornerRadius='6' Padding='12,7'>
            <ContentPresenter ContentSource='Header'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='b' Property='Background' Value='#253043'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='Expander'>
    <Setter Property='Foreground' Value='#9DA8BB'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Expander'>
          <StackPanel>
            <ToggleButton x:Name='tb' IsChecked='{Binding IsExpanded, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}' Cursor='Hand' FocusVisualStyle='{x:Null}'>
              <ToggleButton.Template>
                <ControlTemplate TargetType='ToggleButton'>
                  <Border Background='Transparent' Padding='0,4'>
                    <StackPanel Orientation='Horizontal'>
                      <Path x:Name='arrow' Data='M2,1 L7,6 L2,11' Stroke='#9DA8BB' StrokeThickness='1.8' Width='10' Height='12' Margin='0,0,8,0' VerticalAlignment='Center' RenderTransformOrigin='0.5,0.5'>
                        <Path.RenderTransform><RotateTransform x:Name='rot' Angle='0'/></Path.RenderTransform>
                      </Path>
                      <ContentPresenter Content='{Binding Header, RelativeSource={RelativeSource AncestorType=Expander}}' VerticalAlignment='Center'/>
                    </StackPanel>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property='IsChecked' Value='True'><Setter TargetName='arrow' Property='RenderTransform'><Setter.Value><RotateTransform Angle='90'/></Setter.Value></Setter></Trigger>
                    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='arrow' Property='Stroke' Value='#2DD4BF'/></Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </ToggleButton.Template>
            </ToggleButton>
            <ContentPresenter x:Name='content' Visibility='Collapsed' Margin='0,4,0,0'/>
          </StackPanel>
          <ControlTemplate.Triggers>
            <Trigger Property='IsExpanded' Value='True'><Setter TargetName='content' Property='Visibility' Value='Visible'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";
    }
}

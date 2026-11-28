using System;
using System.Windows.Data;

namespace RetroBar.Converters
{
    /// <summary>
    /// Builds a utilities:MonitorOffset.Tag value from Taskbar.IsWeatherShown and a base tag name (the ConverterParameter): the
    /// parameter as it is while the weather is shown, with "NoWeather" after it while it is hidden - the CPU temperature and the
    /// memory are then the first in the tray box, and have their own place there (see CpuTempShownToMonitorTagConverter, the same for
    /// the CPU temperature).
    /// </summary>
    [ValueConversion(typeof(bool), typeof(string))]
    public class WeatherShownToMonitorTagConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            if (parameter is not string baseTag || string.IsNullOrEmpty(baseTag))
            {
                return null;
            }

            return value is false ? baseTag + "NoWeather" : baseTag;
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Proofsheet
{
    public static class Samples
    {
        public const string Title = "Amalfi Coast";
        public const string Footer = "ITALY   /   AUGUST 2026";
        public const string ProofFooter = Footer + "     •     SELECT YOUR FAVORITES";

        static readonly Lazy<List<Photo>> roll = new Lazy<List<Photo>>(Decode);
        public static Stream Asset(string name)
        {
            return typeof(Samples).Assembly.GetManifestResourceStream("Proofsheet." + name)
                ?? File.OpenRead(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets", name));
        }

        static List<Photo> Decode()
        {
            var photos = new List<Photo>();
            using (var stream = Asset("Amalfi.png"))
            {
                BitmapFrame atlas = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                int tw = atlas.PixelWidth / 4, th = atlas.PixelHeight / 3;
                for (int i = 0; i < 12; i++)
                {
                    var tile = new CroppedBitmap(atlas, new Int32Rect(i % 4 * tw + 2, i / 4 * th + 2, tw - 4, th - 4));
                    var encoder = new JpegBitmapEncoder { QualityLevel = 97 };
                    encoder.Frames.Add(BitmapFrame.Create(tile));
                    using (var ms = new MemoryStream())
                    {
                        encoder.Save(ms);
                        photos.Add(Photo.Sample(ms.ToArray(), "DSC_" + (4811 + i) + ".jpg", new DateTime(2026, 8, 16, 9, 42, 0).AddMinutes(i * 47)));
                    }
                }
            }
            return photos;
        }

        public static Photo Get(string name)
        {
            var source = roll.Value.FirstOrDefault(p => p.Name == name);
            if (source == null) throw new InvalidDataException("Unknown example image.");
            return source.Copy();
        }

        public static Project Example()
        {
            var p = new Project { Example = true, Photos = roll.Value.Select(photo => photo.Copy()).ToList() };
            p.Settings.Title = Title;
            p.Settings.Footer = Footer;
            return p;
        }
    }
}

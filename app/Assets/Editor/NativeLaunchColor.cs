using System.IO;
using System.Xml.Linq;
using UnityEditor;
using UnityEditor.Callbacks;

public static class NativeLaunchColor
{
    [PostProcessBuild(100)]
    public static void Apply(BuildTarget target, string output)
    {
        if (target != BuildTarget.iOS) return;
        foreach (var file in Directory.GetFiles(output, "LaunchScreen-*.storyboard")) {
            var document = XDocument.Load(file);
            foreach (var node in document.Descendants("color")) {
                if ((string)node.Attribute("key") != "backgroundColor") continue;
                node.RemoveAttributes();
                node.SetAttributeValue("key", "backgroundColor");
                node.SetAttributeValue("red", "0.9882352941");
                node.SetAttributeValue("green", "0.9882352941");
                node.SetAttributeValue("blue", "0.9803921569");
                node.SetAttributeValue("alpha", "1");
                node.SetAttributeValue("colorSpace", "custom");
                node.SetAttributeValue("customColorSpace", "sRGB");
            }
            document.Save(file);
        }
    }
}

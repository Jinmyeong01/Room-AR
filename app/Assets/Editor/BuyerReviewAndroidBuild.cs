#if UNITY_ANDROID
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEditor.Android;

public sealed class BuyerReviewAndroidBuild : IPostGenerateGradleAndroidProject
{
    public int callbackOrder => 0;

    public void OnPostGenerateGradleAndroidProject(string libraryRoot)
    {
        // Android 11+ filters PackageManager results unless the service is declared.
        var path = Path.Combine(libraryRoot, "src", "main", "AndroidManifest.xml");
        var manifest = XDocument.Load(path);
        var root = manifest.Root;
        var queries = root.Element("queries");
        if (queries == null) {
            queries = new XElement("queries");
            root.AddFirst(queries);
        }
        XNamespace android = "http://schemas.android.com/apk/res/android";
        const string service = "android.support.customtabs.action.CustomTabsService";
        if (queries.Elements("intent").Elements("action").Any(e => (string)e.Attribute(android + "name") == service)) return;
        queries.Add(new XElement("intent", new XElement("action", new XAttribute(android + "name", service))));
        manifest.Save(path);
    }
}
#endif

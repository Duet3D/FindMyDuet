using System;
using System.IO;
using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Webkit;
using Android.Widget;
using Android.Window;

namespace com.chham.FindMyDuet;

[Activity(Theme = "@style/AppTheme.NoActionBar",Label = "@string/ApplicationName", ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.KeyboardHidden | ConfigChanges.UiMode)]
public class BrowserActivity : Activity
{
    /// <summary>Intent extra holding the address of the board to open</summary>
    public const string UrlExtra = "url";

    private const int FileChooserRequestCode = 1;
    private const int StoragePermissionRequestCode = 2;

    private WebView _webView;
    private IValueCallback _fileChooserCallback;
    private Action _pendingSave;

    /// <summary>Host of the board this activity was opened for, used to tell its own links from external ones</summary>
    public string BoardHost { get; private set; }

    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.Browser);

        _webView = FindViewById<WebView>(Resource.Id.webContent);
        _webView.Settings.JavaScriptEnabled = true;
        _webView.Settings.DomStorageEnabled = true;
        _webView.Settings.DatabaseEnabled = true;
        _webView.Settings.UseWideViewPort = true;
        _webView.Settings.LoadWithOverviewMode = true;
        _webView.SetWebViewClient(new DuetWebViewClient(this));
        _webView.SetWebChromeClient(new DuetWebChromeClient(this));
        _webView.SetDownloadListener(new DuetDownloadListener(this));
        _webView.AddJavascriptInterface(new AppInterface(this), "app");

#if DEBUG
        WebView.SetWebContentsDebuggingEnabled(true);
#endif

        // Android 13+ delivers Back only to registered callbacks once enableOnBackInvokedCallback is set,
        // and apps targeting Android 16 never see KEYCODE_BACK at all
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(IOnBackInvokedDispatcher.PriorityDefault, new BackCallback(NavigateBack));
        }

        string url = Intent.GetStringExtra(UrlExtra);
        BoardHost = Android.Net.Uri.Parse(url).Host;
        if (savedInstanceState is null)
        {
            _webView.LoadUrl(url);
        }
        else
        {
            _webView.RestoreState(savedInstanceState);
        }
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        _webView.SaveState(outState);
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent e)
    {
        if (keyCode == Keycode.Back && !OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            NavigateBack();
            return true;
        }
        return base.OnKeyDown(keyCode, e);
    }

    // Back walks the web interface's history like a browser and returns to the device list once it is exhausted
    private void NavigateBack()
    {
        if (_webView.CanGoBack())
        {
            _webView.GoBack();
        }
        else
        {
            Finish();
        }
    }

    /// <summary>Hand a link that does not belong to the board's web interface to the system browser</summary>
    public void OpenExternal(Android.Net.Uri url)
    {
        try
        {
            StartActivity(new Intent(Intent.ActionView, url));
        }
        catch (ActivityNotFoundException)
        {
            Toast.MakeText(this, Resource.String.NoBrowser, ToastLength.Long).Show();
        }
    }

    /// <summary>Let the user pick a file for an upload started from the web interface</summary>
    public bool ShowFileChooser(IValueCallback callback, WebChromeClient.FileChooserParams parameters)
    {
        // The file input stays unresponsive until the pending callback has been answered
        _fileChooserCallback?.OnReceiveValue(null);
        _fileChooserCallback = callback;

        try
        {
            StartActivityForResult(parameters.CreateIntent(), FileChooserRequestCode);
        }
        catch (ActivityNotFoundException)
        {
            _fileChooserCallback = null;
            return false;
        }
        return true;
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent data)
    {
        base.OnActivityResult(requestCode, resultCode, data);

        if (requestCode == FileChooserRequestCode && _fileChooserCallback is not null)
        {
            _fileChooserCallback.OnReceiveValue(WebChromeClient.FileChooserParams.ParseResult((int)resultCode, data));
            _fileChooserCallback = null;
        }
    }

    /// <summary>Save a file the web interface generated in the browser, see the blob hook in <see cref="DuetWebViewClient"/></summary>
    public void SaveFile(string fileName, string dataUrl)
    {
        byte[] content = DataUrl.Decode(dataUrl);
        if (content is null)
        {
            Toast.MakeText(this, GetString(Resource.String.FileNotSaved, fileName), ToastLength.Long).Show();
            return;
        }
        WithStorageAccess(() => WriteToDownloads(fileName, content));
    }

    /// <summary>Download a file the web interface linked to directly</summary>
    public void DownloadFile(string url, string contentDisposition, string mimeType)
    {
        string fileName = URLUtil.GuessFileName(url, contentDisposition, mimeType);
        WithStorageAccess(() =>
        {
            DownloadManager.Request request = new(Android.Net.Uri.Parse(url));
            request.SetDestinationInExternalPublicDir(Android.OS.Environment.DirectoryDownloads, fileName);
            request.SetNotificationVisibility(DownloadVisibility.VisibleNotifyCompleted);
            ((DownloadManager)GetSystemService(DownloadService)).Enqueue(request);
        });
    }

    // Writing outside the app's own directories requires an explicit permission before Android 10
    private void WithStorageAccess(Action save)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(29) || CheckSelfPermission(Manifest.Permission.WriteExternalStorage) == Permission.Granted)
        {
            save();
            return;
        }

        _pendingSave = save;
        RequestPermissions([Manifest.Permission.WriteExternalStorage], StoragePermissionRequestCode);
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);

        if (requestCode == StoragePermissionRequestCode)
        {
            if (grantResults.Length > 0 && grantResults[0] == Permission.Granted)
            {
                _pendingSave?.Invoke();
            }
            else
            {
                Toast.MakeText(this, Resource.String.StoragePermissionRequired, ToastLength.Long).Show();
            }
            _pendingSave = null;
        }
    }

    private void WriteToDownloads(string fileName, byte[] content)
    {
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                ContentValues values = new();
                values.Put(MediaStore.IMediaColumns.DisplayName, fileName);
                values.Put(MediaStore.IMediaColumns.RelativePath, Android.OS.Environment.DirectoryDownloads);
                using Stream stream = ContentResolver.OpenOutputStream(ContentResolver.Insert(MediaStore.Downloads.ExternalContentUri, values));
                stream.Write(content, 0, content.Length);
            }
            else
            {
                Java.IO.File downloads = Android.OS.Environment.GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryDownloads);
                downloads.Mkdirs();
                File.WriteAllBytes(Path.Combine(downloads.AbsolutePath, fileName), content);
            }
            Toast.MakeText(this, GetString(Resource.String.FileSaved, fileName), ToastLength.Short).Show();
        }
        catch (Exception e)
        {
            Toast.MakeText(this, GetString(Resource.String.FileNotSaved, fileName), ToastLength.Long).Show();
            Console.WriteLine($"ERROR: Failed to save {fileName}: {e}");
        }
    }
}

internal class BackCallback : Java.Lang.Object, IOnBackInvokedCallback
{
    private readonly Action _onBack;

    public BackCallback(Action onBack)
    {
        _onBack = onBack;
    }

    public void OnBackInvoked()
    {
        _onBack();
    }
}

internal class DuetWebViewClient : WebViewClient
{
    // DWC saves generated files by clicking a synthetic anchor with a blob: URL, which the download listener
    // never sees, so hand those to the JS bridge instead
    private const string BlobDownloadHook = @"(function() {
	if (window.__findMyDuetHook) { return; }
	window.__findMyDuetHook = true;
	var click = HTMLAnchorElement.prototype.click;
	HTMLAnchorElement.prototype.click = function() {
		if (this.href && this.href.indexOf('blob:') === 0 && this.hasAttribute('download')) {
			var name = this.getAttribute('download');
			fetch(this.href).then(function(response) { return response.blob(); }).then(function(blob) {
				var reader = new FileReader();
				reader.onloadend = function() { app.saveFile(name, reader.result); };
				reader.readAsDataURL(blob);
			});
			return;
		}
		click.call(this);
	};
})();";

    private readonly BrowserActivity _activity;

    public DuetWebViewClient(BrowserActivity activity)
    {
        _activity = activity;
    }

    public override bool ShouldOverrideUrlLoading(WebView view, IWebResourceRequest request)
    {
        if (request.Url.Host == _activity.BoardHost)
        {
            return false;
        }

        _activity.OpenExternal(request.Url);
        return true;
    }

    public override void OnPageFinished(WebView view, string url)
    {
        base.OnPageFinished(view, url);
        view.EvaluateJavascript(BlobDownloadHook, null);
    }
}

internal class DuetWebChromeClient : WebChromeClient
{
    private readonly BrowserActivity _activity;

    public DuetWebChromeClient(BrowserActivity activity)
    {
        _activity = activity;
    }

    public override bool OnShowFileChooser(WebView webView, IValueCallback filePathCallback, FileChooserParams fileChooserParams)
    {
        return _activity.ShowFileChooser(filePathCallback, fileChooserParams);
    }
}

internal class DuetDownloadListener : Java.Lang.Object, IDownloadListener
{
    private readonly BrowserActivity _activity;

    public DuetDownloadListener(BrowserActivity activity)
    {
        _activity = activity;
    }

    public void OnDownloadStart(string url, string userAgent, string contentDisposition, string mimetype, long contentLength)
    {
        _activity.DownloadFile(url, contentDisposition, mimetype);
    }
}

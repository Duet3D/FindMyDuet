using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net.Wifi;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace com.chham.FindMyDuet;

[Activity(Label = "@string/ApplicationName", MainLauncher = true, ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.KeyboardHidden | ConfigChanges.UiMode)]
public class DevicesActivity : Activity
{
    // Discovery keeps running for as long as the list is shown, this is only how long an empty
    // list is presented as a scan in progress rather than as an empty network
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(5);

    // Grace period between stopping and restarting discovery
    private static readonly TimeSpan RestartDelay = TimeSpan.FromMilliseconds(500);

    private const string AutoConnectPreference = "autoConnect";

    private readonly List<DuetBoard> _boards = [];
    private WifiManager.MulticastLock _multicastLock;
    private MDNSFinder _finder;
    private bool _settling, _autoConnectArmed, _scanPending, _openingBoard;
    private int _scanId;

    private void UpdateViews()
    {
        bool waiting = _settling && _boards.Count == 0;
        FindViewById<RelativeLayout>(Resource.Id.rlProgress).Visibility = waiting ? ViewStates.Visible : ViewStates.Gone;
        FindViewById<LinearLayout>(Resource.Id.llNoDevices).Visibility = (!_settling && _boards.Count == 0) ? ViewStates.Visible : ViewStates.Gone;
        FindViewById<ListView>(Resource.Id.lvDevices).Visibility = (_boards.Count != 0) ? ViewStates.Visible : ViewStates.Gone;
        FindViewById<Button>(Resource.Id.btnScanNetwork).Visibility = waiting ? ViewStates.Gone : ViewStates.Visible;
    }

    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.Devices);

        _multicastLock = ((WifiManager)ApplicationContext.GetSystemService(Context.WifiService)).CreateMulticastLock("FindMyDuet mDNS");
        _finder = new MDNSFinder(this);
        _finder.BoardFound += board => RunOnUiThread(() => AddBoard(board));

        FindViewById<Button>(Resource.Id.btnScanNetwork).Click += (sender, args) => { _autoConnectArmed = false; _ = ScanNetworkAsync(); };
        FindViewById<ListView>(Resource.Id.lvDevices).ItemClick += (sender, args) => OpenBoard(_boards[args.Position]);

        CheckBox autoConnect = FindViewById<CheckBox>(Resource.Id.cbAutoConnect);
        autoConnect.Checked = GetPreferences(FileCreationMode.Private).GetBoolean(AutoConnectPreference, true);
        autoConnect.CheckedChange += (sender, args) => GetPreferences(FileCreationMode.Private).Edit().PutBoolean(AutoConnectPreference, args.IsChecked).Apply();

        // A list recreated after the process was killed is reached by leaving the web interface, so it stays on screen
        _autoConnectArmed = savedInstanceState is null;
    }

    protected override void OnStart()
    {
        base.OnStart();

        // Held for as long as the list is on screen because the WiFi chip keeps filtering multicast
        // for a moment after the lock is taken, which loses the replies of a scan started right away
        _multicastLock.Acquire();

        // Android hands out a second OnStart on some launches, which must not disturb a running scan
        if (!_scanPending && !_finder.IsRunning)
        {
            _ = ScanNetworkAsync();
        }
    }

    protected override void OnStop()
    {
        base.OnStop();

        // Since Android 12 Back keeps the list alive in the background, so the next launch only restarts it.
        // Leaving the app arms auto-connect for that launch, opening a board or the screen going off does not
        if (!_openingBoard && ((PowerManager)GetSystemService(PowerService)).IsInteractive)
        {
            _autoConnectArmed = true;
        }
        _openingBoard = false;

        _finder.Stop();
        _multicastLock.Release();
    }

    private async Task ScanNetworkAsync()
    {
        int id = ++_scanId;
        _scanPending = true;
        _boards.Clear();
        RefreshList();
        _settling = true;
        UpdateViews();

        try
        {
            // Discovery is always restarted because the platform reports every service only once per
            // run, and it always gets a breather first because the listeners are torn down
            // asynchronously - starting again too soon leaves the platform with discovery stopped
            _finder.Stop();
            await Task.Delay(RestartDelay);
            if (id != _scanId)
            {
                return;
            }
            _finder.Start();
            _scanPending = false;
        }
        catch (Exception e)
        {
            _scanPending = false;
            _settling = false;
            UpdateViews();
            Toast.MakeText(this, GetString(Resource.String.ScanFailed, e.GetType().Name), ToastLength.Long).Show();
            Console.WriteLine($"ERROR: mDNS scan failed: {e}");
            return;
        }

        await Task.Delay(SettleTime);
        if (id != _scanId)
        {
            return;
        }

        _settling = false;
        UpdateViews();
    }

    private void AddBoard(DuetBoard board)
    {
        if (!_boards.Contains(board))
        {
            // The same board is announced once per interface it can be reached on
            _boards.Add(board);
            RefreshList();
            UpdateViews();

            if (_autoConnectArmed && FindViewById<CheckBox>(Resource.Id.cbAutoConnect).Checked)
            {
                OpenBoard(board);
            }
        }
    }

    // The adapter is rebuilt rather than notified because its Java peer wraps a snapshot of the list
    private void RefreshList()
    {
        FindViewById<ListView>(Resource.Id.lvDevices).Adapter = new ArrayAdapter(this, Android.Resource.Layout.SimpleListItem1, _boards.ToList());
    }

    private void OpenBoard(DuetBoard board)
    {
        _autoConnectArmed = false;
        _openingBoard = true;

        Intent webIntent = new(this, typeof(BrowserActivity));
        webIntent.PutExtra(BrowserActivity.UrlExtra, board.Url);
        StartActivity(webIntent);
    }
}

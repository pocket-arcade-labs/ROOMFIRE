package com.pocketarcade.roomfire;

import android.app.Activity;
import android.content.Context;
import android.net.ConnectivityManager;
import android.net.LinkAddress;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.RouteInfo;
import android.net.wifi.WifiManager;
import android.util.Log;
import java.net.Inet4Address;
import java.net.InetAddress;

/**
 * The network that the phones in a room share. Android sends through the network that has the internet: on a Wi-Fi
 * without it that is the phone's mobile connection, and with a VPN on it is the VPN, and from there no other phone in
 * the room is reached. So while a room is open the game's traffic is tied to the network the room is on. Where that is
 * Android's own choice, as usual, nothing is done. Called from C# (NetSession).
 */
public final class RoomNetwork {
    private static WifiManager.WifiLock awake;

    private RoomNetwork() {}

    /** This phone's address on its Wi-Fi or cable, or an empty text, also when the phone is a hotspot itself. */
    public static String address(Activity activity) {
        ConnectivityManager networks = networks(activity);
        for (Network network : networks.getAllNetworks()) {
            NetworkCapabilities is = networks.getNetworkCapabilities(network);
            LinkProperties link = networks.getLinkProperties(network);
            if (is == null || link == null || is.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) continue;
            if (!is.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) && !is.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)) continue;
            for (LinkAddress own : link.getLinkAddresses()) {
                InetAddress at = own.getAddress();
                if (at instanceof Inet4Address && at.isSiteLocalAddress()) return at.getHostAddress();
            }
        }
        return "";
    }

    /** Before the game's sockets open. Returns which network the game was tied to, or an empty text. */
    public static String use(Activity activity, String address) throws Exception {
        stayAwake(activity, true);
        ConnectivityManager networks = networks(activity);
        InetAddress room = InetAddress.getByName(address); // digits: nothing is looked up
        if (has(networks, networks.getActiveNetwork(), room)) return "";
        for (Network network : networks.getAllNetworks()) {
            // A host on its own hotspot finds none here, and needs none.
            if (has(networks, network, room) && networks.bindProcessToNetwork(network)) return "network " + network;
        }
        return "";
    }

    /** After the room: Android chooses again. */
    public static void leave(Activity activity) {
        stayAwake(activity, false);
        networks(activity).bindProcessToNetwork(null);
    }

    /**
     * A phone's Wi-Fi may sleep between two packets, and what comes meanwhile waits: the word that a shot hit, which is to
     * be there within 80 ms. Android keeps it awake for a game that asks, with the screen on and the game in front.
     */
    private static void stayAwake(Activity activity, boolean on) {
        try {
            if (awake == null) {
                WifiManager wifi = (WifiManager) activity.getApplicationContext().getSystemService(Context.WIFI_SERVICE);
                awake = wifi.createWifiLock(WifiManager.WIFI_MODE_FULL_LOW_LATENCY, "ROOMFIRE");
                awake.setReferenceCounted(false);
            }
            if (on) awake.acquire();
            else awake.release();
        } catch (RuntimeException e) {
            Log.w("ROOMFIRE", "The Wi-Fi sleeps when it likes: " + e);
        }
    }

    private static ConnectivityManager networks(Activity activity) {
        return (ConnectivityManager) activity.getSystemService(Context.CONNECTIVITY_SERVICE);
    }

    /** Whether the address is a neighbour there. Mobile networks and VPNs have routes to everywhere, some in two halves: those say nothing. */
    private static boolean has(ConnectivityManager networks, Network network, InetAddress address) {
        LinkProperties link = network == null ? null : networks.getLinkProperties(network);
        if (link == null) return false;
        for (RouteInfo route : link.getRoutes())
            if (route.getDestination().getPrefixLength() >= 8 && route.matches(address)) return true;
        return false;
    }
}

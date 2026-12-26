// The game in a browser asks the page round it (tools/web/index.html) for the phone's camera. All that is done with it
// stands in the page, which can change without a new build of the game; without such a page there is no camera.
mergeInto(LibraryManager.library, {
  // 1: the page has the camera, and the player wants their own room.
  RoomfireOwnRoom: function () {
    return self.roomfire && self.roomfire.own() ? 1 : 0;
  },

  // Once a frame: the camera's newest picture into the texture (0: none is wanted now, but the camera goes on), and what
  // belongs to it into the two lists. PageCamera.cs says what the lists and the answer mean.
  RoomfirePicture__deps: ['$GL'],
  RoomfirePicture: function (texture, told, tolds, small, bytes) {
    if (!self.roomfire) return 0;
    return self.roomfire.picture(GL.textures, texture,
      HEAPF32.subarray(told >>> 2, (told >>> 2) + tolds), HEAPU8.subarray(small >>> 0, (small >>> 0) + bytes));
  }
});

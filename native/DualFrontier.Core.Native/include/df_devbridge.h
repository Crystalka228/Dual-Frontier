#ifndef DF_DEVBRIDGE_H
#define DF_DEVBRIDGE_H

#include <stdint.h>

#include "df_capi.h" /* df_status, DF_OK, DF_ERR_INVALID_HANDLE, df_world_handle, DF_API */

#ifdef __cplusplus
extern "C" {
#endif

/*
 * The development bridge: how a tool outside the game asks a running engine
 * what it is doing, steps it, gets a picture of it and presses its keys. It exists for
 * development only; a shipped game does not contain it.
 *
 * WHO TALKS TO WHOM
 *
 *   tool  --socket-->  host (C#, inside the engine)  --call()-->  provider
 *
 * A provider answers operations. There are two: the native one (C++, this
 * library) knows the raw storage, the managed one (C#) knows names, time, mods
 * and the screen. Both are reached through the same small table, df_devbridge_table.
 * The host picks the provider by the number of the operation, calls it on the
 * right thread and sends the answer back. Native code never calls managed code
 * (KERNEL_ARCHITECTURE section 4, Rule 5): the host calls both tables.
 *
 * The C# twin of this file is src/DualFrontier.Core.Interop/DevBridge. A test
 * reads this file and compares the two, so every constant here is one plain
 * number and every struct field stands on its own line.
 *
 * DATA
 *
 *   - Integers have a fixed width and are little-endian; float is IEEE 754,
 *     32 bits. Struct fields have natural alignment and no hidden padding.
 *   - A string is a length in bytes followed by that many bytes of UTF-8, with
 *     no terminating zero. The length is a field of a struct; the bytes come
 *     directly after the struct.
 *   - An entity is one uint64_t: the low 32 bits are its index, the high 32 its
 *     version. An index is used again after its entity dies, with another
 *     version, so the two together name one entity for ever.
 *   - A tick is one step of the simulation. A tick number in a reply is how many
 *     ticks have finished since the start of the scene: 0 before the first one, and
 *     while no scene runs.
 *   - JSON is used only where the answer is a tree. A reader ignores the keys it
 *     does not know.
 */

/*
 * Version of this contract, apart from the version of the library
 * (df_abi_version). MINOR rises with a new operation or JSON key, MAJOR with
 * any change to a number, a struct or a meaning. Packed as
 * (MAJOR << 16) | MINOR. The two sides work together when MAJOR is equal.
 */
#define DF_DEVBRIDGE_VERSION_MAJOR 1
#define DF_DEVBRIDGE_VERSION_MINOR 2

/*
 * Status codes. 0 is success, a negative code is a mistake of the caller that
 * repeating will not cure, a positive code is a condition of the moment
 * (IDENTITY_AND_ABI_CONTRACT section 4, error contract).
 *
 * df_capi.h defines DF_OK (0) and DF_ERR_INVALID_HANDLE (-1: the ctx of the
 * table is null). Any status but DF_OK means that the operation changed nothing.
 */
#define DF_ERR_SIZE_MISMATCH      -3   /* the request is not as long as the operation says */
#define DF_ERR_UNSUPPORTED        -7   /* this provider does not have the operation */
#define DF_ERR_INVALID_ARGUMENT   -8   /* a value outside its range, or a null pointer */
#define DF_ERR_INVALID_STATE      -9   /* not possible now: a step while the simulation runs, or no scene runs */
#define DF_COND_NOT_FOUND          1   /* no such entity, component or name */
#define DF_COND_BUFFER_TOO_SMALL   3   /* *out_len holds the size that is needed */
#define DF_COND_PENDING            5   /* not done and not started; ask again */
#define DF_COND_BUSY               7   /* the engine itself needs the simulation to stand still */
#define DF_FAIL_PROVIDER         100   /* the provider failed inside; when a tool gets
                                          this in a reply, the engine goes on */

/*
 * The one function of a provider.
 *
 *   ctx      the ctx of the table, passed back unchanged
 *   op       a DF_DEVBRIDGE_OP_ number
 *   req      the request of that operation, req_len bytes long; its length must
 *            be exact. "Request: none" means req_len 0, and req may be null.
 *   out      where the reply goes, out_cap bytes long; may be null when out_cap
 *            is 0
 *   out_len  receives the length of the reply; must not be null
 *
 * The caller owns every buffer. The provider uses them only during the call and
 * keeps no pointer. They need no alignment.
 *
 * A BUFFER THAT IS TOO SMALL. The call returns DF_COND_BUFFER_TOO_SMALL, sets
 * *out_len to the size it needs, writes nothing to out and does nothing else.
 * Get a buffer of that size and call again. The answer may have grown in
 * between, so do this in a loop. A first call with out_cap 0 asks for the size.
 * After any other status but DF_OK, *out_len is 0.
 *
 * THREADS. An operation runs on the thread of its group (below), and the caller
 * must already be on it: the provider neither checks nor switches. "Simulation
 * thread" always means between two ticks, never inside one.
 *
 * A CALL THAT TAKES LONG. The function returns when the work is done; there is no
 * second call to collect a result. Only DF_DEVBRIDGE_OP_SIM_STEP can take long,
 * and DF_DEVBRIDGE_MAX_STEP_TICKS bounds it. A provider that must first let its
 * thread go on, as a picture must wait for the next frame, returns
 * DF_COND_PENDING, and the host repeats the same call on the next turn of that
 * thread. What a tool sees of this is written at the socket, below.
 */
typedef df_status (*df_devbridge_call_fn)(void* ctx,
                                          uint32_t op,
                                          const void* req,
                                          uint32_t req_len,
                                          void* out,
                                          uint32_t out_cap,
                                          uint32_t* out_len);

/*
 * A provider. struct_size is the size of the struct its writer knew; fields are
 * only ever added at the end.
 */
typedef struct {
    uint32_t             struct_size;
    uint32_t             version;      /* (MAJOR << 16) | MINOR of this contract */
    void*                ctx;
    df_devbridge_call_fn call;
} df_devbridge_table;

/*
 * Fills out_table with the native provider over one world. Set
 * out_table->struct_size to sizeof(df_devbridge_table) first.
 *
 * Returns DF_OK; DF_ERR_INVALID_HANDLE for a null argument;
 * DF_ERR_SIZE_MISMATCH when struct_size is smaller than this table.
 *
 * The table borrows the world: do not call it after the world is destroyed. It
 * holds no memory, so there is nothing to release.
 *
 * This function is in the library only when it is built with the CMake option
 * DF_DEVBRIDGE, which is off by default. A library without it is complete: read
 * the missing symbol as "the bridge is not built in". For the same reason it
 * does not raise the version that df_abi_version reports. That number says what
 * every library of that version has, and here two libraries of the same version
 * differ.
 */
DF_API df_status df_devbridge_native_table(df_world_handle world,
                                           df_devbridge_table* out_table);

/*
 * Limits.
 */
#define DF_DEVBRIDGE_MAX_PAYLOAD_BYTES 67108864   /* one message on the socket, without its header */
#define DF_DEVBRIDGE_MAX_STEP_TICKS 1000          /* one DF_DEVBRIDGE_OP_SIM_STEP */
#define DF_DEVBRIDGE_MAX_INPUT_COUNT 100          /* presses, clicks or notches of one input operation */

/*
 * OPERATIONS
 *
 * op & DF_DEVBRIDGE_GROUP_MASK is the group. The group decides the provider and
 * the thread.
 *
 * Every operation can also return DF_ERR_INVALID_HANDLE, DF_ERR_UNSUPPORTED,
 * DF_ERR_SIZE_MISMATCH, DF_ERR_INVALID_ARGUMENT for a null pointer,
 * DF_COND_BUFFER_TOO_SMALL and DF_FAIL_PROVIDER. "Status" below names what comes
 * on top of these and DF_OK.
 *
 * SCENES. An engine runs one scene at a time or none, as in its main menu, and
 * can run one after the other; the connection stays. While none runs, the host
 * answers every operation of the two groups of the simulation thread with
 * DF_ERR_INVALID_STATE, and all others work. A request for that thread that nobody
 * has begun when its scene ends gets the same answer; it did nothing. The hold of
 * the bridge on the pause is the tool's and not the scene's: held at the end of
 * one scene, it holds the next one ahead of its first tick.
 */
#define DF_DEVBRIDGE_GROUP_MASK        0xFF00
#define DF_DEVBRIDGE_GROUP_NATIVE_SIM  0x0100   /* native provider, simulation thread */
#define DF_DEVBRIDGE_GROUP_ANY         0x0200   /* managed provider, any thread */
#define DF_DEVBRIDGE_GROUP_SIM         0x0300   /* managed provider, simulation thread */
#define DF_DEVBRIDGE_GROUP_MAIN        0x0400   /* managed provider, main thread (window, picture) */

/*
 * A reply that is a list starts with this struct; the items follow it directly.
 */
typedef struct {
    uint32_t count;   /* items in this reply */
    uint32_t total;   /* items there are; more than count when a limit cut the list */
} df_devbridge_list;

/*
 * ---- 0x01xx: native provider, simulation thread ----
 *
 * These only read. A span (a read-only view of storage) or a write batch
 * (changes collected but not applied) that somebody holds does not stop them: the
 * reply shows the world without the changes that a batch still holds. They leave
 * no span, view or batch behind.
 * Status: the host answers DF_COND_BUSY while the engine holds the pause to edit
 * mods, because the simulation thread may not touch the world then.
 */

/*
 * How many entities are alive.
 * Request: none.  Reply: df_devbridge_entity_count.
 */
#define DF_DEVBRIDGE_OP_WORLD_ENTITY_COUNT 0x0101

typedef struct {
    uint32_t alive;
} df_devbridge_entity_count;

/*
 * The component types the storage knows, by rising type_id. Names are not known
 * here; DF_DEVBRIDGE_OP_COMPONENT_LIST has them.
 * Request: none.  Reply: df_devbridge_list, then count df_devbridge_component_type.
 */
#define DF_DEVBRIDGE_OP_WORLD_COMPONENT_TYPES 0x0102

typedef struct {
    uint32_t type_id;
    uint32_t component_size;   /* bytes of one component */
    uint32_t row_count;        /* stored rows; a dead entity keeps its rows until the
                                  engine clears them, so this can exceed the number
                                  of living entities that hold the component */
} df_devbridge_component_type;

/*
 * The living entities that hold one component, by rising index.
 * Request: df_devbridge_entities_with_request.
 * Reply: df_devbridge_list, then count entities (uint64_t each).
 * Status: DF_COND_NOT_FOUND when the storage does not know type_id.
 */
#define DF_DEVBRIDGE_OP_WORLD_ENTITIES_WITH 0x0103

typedef struct {
    uint32_t type_id;
    uint32_t offset;   /* entities to skip; past the end gives an empty list */
    uint32_t limit;    /* most entities to return; 0 asks for the total alone */
} df_devbridge_entities_with_request;

/*
 * One component of one entity, as it lies in memory.
 * Request: df_devbridge_component_bytes_request.
 * Reply: the bytes; *out_len is the size of the component.
 * Status: DF_COND_NOT_FOUND when the entity is dead, the type is not known, or
 * the entity does not hold it.
 */
#define DF_DEVBRIDGE_OP_WORLD_COMPONENT_BYTES 0x0104

typedef struct {
    uint64_t entity;
    uint32_t type_id;
    uint32_t reserved;   /* 0 */
} df_devbridge_component_bytes_request;

/*
 * The fields: named two-dimensional grids beside the components, by rising name
 * (compared byte by byte).
 * Request: none.  Reply: df_devbridge_list, then count records. A record is a
 * df_devbridge_field, the name, and zero bytes up to a multiple of 4; the next
 * record starts record_size bytes after this one.
 */
#define DF_DEVBRIDGE_OP_WORLD_FIELDS 0x0105

typedef struct {
    uint32_t record_size;   /* the whole record, name and zero bytes included */
    uint32_t width;         /* cells */
    uint32_t height;        /* cells */
    uint32_t cell_size;     /* bytes of one cell */
    uint32_t name_length;
} df_devbridge_field;

/*
 * ---- 0x02xx: managed provider, any thread ----
 */

/*
 * Who is there. Send it first, and stop when the MAJOR of contract_version is
 * not yours. This operation keeps its number and its form in every version.
 * Request: none.  Reply: df_devbridge_hello.
 */
#define DF_DEVBRIDGE_OP_HELLO 0x0201

typedef struct {
    uint32_t contract_version;    /* as in df_devbridge_table */
    uint32_t abi_version;         /* df_abi_version of the loaded library */
    uint32_t process_id;
    uint32_t has_native_provider; /* 1, or 0 when the library was built without it: every
                                     0x01xx operation is then DF_ERR_UNSUPPORTED while a
                                     scene runs */
} df_devbridge_hello;

/*
 * The state of the engine as a whole. It is a snapshot that other threads go on
 * changing; it also answers while the simulation thread is busy.
 * Request: none.  Reply: JSON, one object:
 *   "scene"    {"running": true or false, "started": number}: whether a scene
 *              runs, and how many have started, that one included. Without one
 *              nothing is paused or degraded, and the lists are empty
 *   "tick"     number, the ticks finished
 *   "paused"   true or false
 *   "health"   "normal" or "degraded"
 *   "reasons"  why it is degraded: [{"source": "mod" or "core", "mod": id or
 *              null, "fault": text, "tick": number, "advice": text}]
 *   "mods"     [{"id": text, "version": text, "state": "active" or "faulted",
 *              "fault": the first message, or null}]
 *   "systems"  [{"name": text, "phase": number, "owner": text}]
 */
#define DF_DEVBRIDGE_OP_STATUS 0x0202

/*
 * The last lines the engine logged, oldest first.
 * Request: df_devbridge_log_tail_request, then the filter.
 * Reply: UTF-8 text, each line ended by one line feed; empty when no line fits.
 */
#define DF_DEVBRIDGE_OP_LOG_TAIL 0x0203

typedef struct {
    uint32_t max_lines;       /* the host keeps a limited number and may return fewer */
    uint32_t filter_length;   /* only lines that contain the filter; 0 for all */
} df_devbridge_log_tail_request;

/*
 * ---- 0x03xx: managed provider, simulation thread ----
 */

/*
 * The operations of time reply with df_devbridge_sim_state. The answer comes
 * from the simulation thread, so no tick is running when it is written.
 */
typedef struct {
    int64_t  tick;           /* ticks finished */
    uint32_t pause_owners;   /* DF_DEVBRIDGE_PAUSED_BY_ bits; 0 means the simulation runs */
    uint32_t ticks_run;      /* ticks this operation ran; 0 for all but SIM_STEP */
} df_devbridge_sim_state;

/*
 * The simulation stands still while anybody holds the pause. The bridge releases
 * only its own hold.
 */
#define DF_DEVBRIDGE_PAUSED_BY_BRIDGE 1
#define DF_DEVBRIDGE_PAUSED_BY_ENGINE 2   /* the engine itself, as while mods are edited */
#define DF_DEVBRIDGE_PAUSED_BY_SCREEN 8   /* a screen over the scene, as a pause menu; a step goes on under it */

/*
 * Reads the time and the pause.
 * Request: none.  Reply: df_devbridge_sim_state.
 */
#define DF_DEVBRIDGE_OP_SIM_STATE 0x0301

/*
 * Takes the bridge's hold on the pause; harmless when it is held already.
 * Request: none.  Reply: df_devbridge_sim_state. From then on no tick runs but by
 * SIM_STEP.
 */
#define DF_DEVBRIDGE_OP_SIM_PAUSE 0x0302

/*
 * Releases the bridge's hold; harmless when it is not held. The simulation runs
 * on only when pause_owners in the reply is 0.
 * Request: none.  Reply: df_devbridge_sim_state.
 */
#define DF_DEVBRIDGE_OP_SIM_RESUME 0x0303

/*
 * Runs exactly that many ticks, as fast as they go, and stands still again. An
 * engine that is told to shut down, or that takes the pause itself, stops between
 * two ticks; ticks_run is then smaller than ticks.
 * A tick that throws ends the engine: the provider returns DF_FAIL_PROVIDER, the
 * host sends no reply, and the connection ends with the process.
 * Request: df_devbridge_sim_step_request.  Reply: df_devbridge_sim_state.
 * Status: DF_ERR_INVALID_STATE also when the bridge does not hold the pause;
 * DF_COND_BUSY when the engine holds it too; DF_ERR_INVALID_ARGUMENT for 0 ticks
 * or more than DF_DEVBRIDGE_MAX_STEP_TICKS.
 */
#define DF_DEVBRIDGE_OP_SIM_STEP 0x0304

typedef struct {
    uint32_t ticks;
} df_devbridge_sim_step_request;

/*
 * The operations that name a component read the world, so they too answer
 * DF_COND_BUSY while the engine holds the pause to edit mods. A name is the full type name that
 * DF_DEVBRIDGE_OP_COMPONENT_LIST gives, or its last part when only one component
 * ends so. DF_ERR_INVALID_ARGUMENT means that the name fits several components.
 *
 * One component of one entity, field by field.
 * Request: df_devbridge_component_read_request, then the name.
 * Reply: JSON, one object:
 *   "entity"     {"index": number, "version": number}
 *   "component"  the full type name
 *   "owner"      "kernel" or "mod.<id>"
 *   "fields"     {field name: value}. A struct is an object, an enum the name of
 *                its value, an entity as above, engine text a string. A
 *                collection that the component only points at is {"handle":
 *                number}. A float that JSON cannot write is the string "NaN",
 *                "Infinity" or "-Infinity".
 * Status: DF_COND_NOT_FOUND when the entity is dead, no component has the name,
 * or the entity does not hold it; DF_ERR_INVALID_ARGUMENT as above.
 */
#define DF_DEVBRIDGE_OP_COMPONENT_READ 0x0305

typedef struct {
    uint64_t entity;
    uint32_t name_length;
    uint32_t reserved;   /* 0 */
} df_devbridge_component_read_request;

/*
 * DF_DEVBRIDGE_OP_WORLD_ENTITIES_WITH by name in place of number.
 * Request: df_devbridge_entity_query_request, then the name.
 * Reply: df_devbridge_list, then count entities (uint64_t each).
 * Status: DF_COND_NOT_FOUND when no component has the name;
 * DF_ERR_INVALID_ARGUMENT as above.
 */
#define DF_DEVBRIDGE_OP_ENTITY_QUERY 0x0306

typedef struct {
    uint32_t offset;
    uint32_t limit;
    uint32_t name_length;
    uint32_t reserved;   /* 0 */
} df_devbridge_entity_query_request;

/*
 * The component types with their names, by rising id.
 * Request: none.  Reply: JSON, one array:
 *   [{"id": number, "name": full type name, "owner": text, "size": bytes,
 *   "rows": number}]; id, size and rows as in df_devbridge_component_type.
 */
#define DF_DEVBRIDGE_OP_COMPONENT_LIST 0x0307

/*
 * ---- 0x04xx: managed provider, main thread ----
 */

/*
 * A picture of the window. It is of a frame drawn after the request came in, so
 * it shows the result of every operation answered before. The next frame is drawn
 * before a later request for the main thread is done. When that frame is lost, as
 * when the window changes its size, later requests pass the picture, all but
 * those for another picture.
 * Request: none.  Reply: df_devbridge_frame, then height rows of row_bytes bytes,
 * the top row first. A pixel is 4 bytes in the order the format names; the
 * fourth byte means nothing.
 * Status: DF_COND_PENDING until such a frame is drawn; DF_ERR_UNSUPPORTED when
 * the engine was started without capture, or when the window has so many pixels
 * that the reply would pass DF_DEVBRIDGE_MAX_PAYLOAD_BYTES.
 */
#define DF_DEVBRIDGE_OP_FRAME_CAPTURE 0x0401

typedef struct {
    uint32_t width;         /* pixels */
    uint32_t height;        /* pixels */
    uint32_t row_bytes;
    uint32_t format;        /* DF_DEVBRIDGE_FORMAT_ */
    int64_t  tick;          /* ticks finished when the picture was drawn */
    int64_t  frame_index;   /* frames drawn before this one since the start */
} df_devbridge_frame;

#define DF_DEVBRIDGE_FORMAT_BGRA8_SRGB 1
#define DF_DEVBRIDGE_FORMAT_RGBA8_SRGB 2

/*
 * Where the camera looks.
 * Request: none.  Reply: df_devbridge_camera.
 */
#define DF_DEVBRIDGE_OP_CAMERA_GET 0x0402

typedef struct {
    float x;                 /* the point of the world in the middle of the window */
    float y;                 /* grows downwards */
    float zoom;              /* window pixels for one unit of the world */
    float viewport_width;    /* pixels */
    float viewport_height;   /* pixels */
} df_devbridge_camera;

/*
 * Moves the camera, from the next frame on. To change one value, read the others
 * first.
 * Request: df_devbridge_camera_set_request.  Reply: df_devbridge_camera, as it is
 * now.
 * Status: DF_ERR_INVALID_ARGUMENT when a value is not finite or zoom is not above 0.
 */
#define DF_DEVBRIDGE_OP_CAMERA_SET 0x0403

typedef struct {
    float x;
    float y;
    float zoom;
} df_devbridge_camera_set_request;

/*
 * Ends the engine in good order. The reply is sent first, then the engine leaves
 * its frame loop and closes the connection.
 * Request: none.  Reply: empty.
 */
#define DF_DEVBRIDGE_OP_QUIT 0x0404

/*
 * The operations of input put events into the queue that the window fills, and
 * let the game take them before they reply. So the frame that is drawn next shows
 * what they did. Every request leaves one line in the log of the engine.
 *
 * They reply with df_devbridge_input_sent. The game drops an event that nothing
 * on the screen takes; that is no mistake, and taken says it.
 */
typedef struct {
    uint32_t events;   /* put into the queue */
    uint32_t taken;    /* of these, taken by something that is open on the screen */
} df_devbridge_input_sent;

/*
 * A key of the keyboard. A key has the name of its place on an English (US) keyboard,
 * whatever the layout in force writes there: A to Z, Digit0 to Digit9, F1 to F12,
 * Left, Right, Up, Down, Enter, Escape, Space, Tab, Backspace, Delete, Home, End,
 * PageUp, PageDown, Shift, Control, Alt. Large and small letters are the same.
 * Request: df_devbridge_input_key_request, then the name.
 * Reply: df_devbridge_input_sent.
 * Status: DF_COND_NOT_FOUND when no key has the name; DF_ERR_INVALID_ARGUMENT for
 * an action or a modifier that is not named here, a count of 0 or above
 * DF_DEVBRIDGE_MAX_INPUT_COUNT, and a release with a modifier or a count above 1.
 */
#define DF_DEVBRIDGE_OP_INPUT_KEY 0x0405

typedef struct {
    uint32_t action;        /* DF_DEVBRIDGE_KEY_ */
    uint32_t modifiers;     /* DF_DEVBRIDGE_MODIFIER_ bits, held beside the key; no events of their own */
    uint32_t count;
    uint32_t name_length;
} df_devbridge_input_key_request;

#define DF_DEVBRIDGE_KEY_PRESS 1               /* one press, then count - 1 repeats of a held key */
#define DF_DEVBRIDGE_KEY_RELEASE 2
#define DF_DEVBRIDGE_KEY_PRESS_AND_RELEASE 3   /* count times */

#define DF_DEVBRIDGE_MODIFIER_SHIFT 1
#define DF_DEVBRIDGE_MODIFIER_CONTROL 2
#define DF_DEVBRIDGE_MODIFIER_ALT 4

/*
 * The mouse. Every action moves the pointer to the place first, as a hand does. The
 * place is in pixels of the inside of the window, from its upper left corner.
 * Request: df_devbridge_input_mouse_request.
 * Reply: df_devbridge_input_sent.
 * Status: DF_ERR_INVALID_ARGUMENT for a place outside the window, for an action or a
 * button that is not named here, and for a count that does not fit the action.
 */
#define DF_DEVBRIDGE_OP_INPUT_MOUSE 0x0406

typedef struct {
    int32_t  x;
    int32_t  y;
    uint32_t action;   /* DF_DEVBRIDGE_MOUSE_ */
    uint32_t button;   /* DF_DEVBRIDGE_BUTTON_ for a click, else 0 */
    int32_t  count;    /* MOVE: 0. CLICK: how often, from 1. WHEEL: notches, positive for
                          up, and not 0. At most DF_DEVBRIDGE_MAX_INPUT_COUNT either way */
} df_devbridge_input_mouse_request;

#define DF_DEVBRIDGE_MOUSE_MOVE 1
#define DF_DEVBRIDGE_MOUSE_CLICK 2   /* a press and a release */
#define DF_DEVBRIDGE_MOUSE_WHEEL 3

#define DF_DEVBRIDGE_BUTTON_LEFT 1
#define DF_DEVBRIDGE_BUTTON_RIGHT 2
#define DF_DEVBRIDGE_BUTTON_MIDDLE 3

/*
 * THE SOCKET
 *
 * A stream socket of the Unix domain, at the path the engine was started with.
 * It serves one connection at a time and closes a second one at once.
 *
 * Both directions carry messages: this header, then payload_length bytes.
 *
 *   A request has the op, a request_id of the tool's choice and status 0. Its
 *   payload is the request (req) of the operation.
 *   A reply repeats op and request_id. With DF_OK its payload is the reply (out)
 *   of the operation. With any other status it is a short explanation in UTF-8
 *   for a person, which may be empty; do not take it apart.
 *
 * Every request gets one reply, unless the connection ends first. Requests for
 * one thread run in the order they came, but for a picture whose frame was lost
 * (DF_DEVBRIDGE_OP_FRAME_CAPTURE), and replies of different threads overtake each
 * other: match them by request_id. So a tool can send DF_DEVBRIDGE_OP_STATUS while
 * a long step runs and see that the engine lives.
 *
 * WAITING. Wait for the reply as long as the connection stands; a request that has
 * begun is always answered, or the connection ends. DF_COND_PENDING here means
 * that the thread did not take the request in time, or that no frame came in time
 * for a picture, and that the host has dropped the request: it did nothing and
 * will do nothing, so sending it again is safe.
 *
 * SIZE. The host finds the buffer, so a tool sees DF_COND_BUFFER_TOO_SMALL only
 * when the reply would pass DF_DEVBRIDGE_MAX_PAYLOAD_BYTES: ask for less. A message
 * that says it is longer than that ends the connection.
 */
typedef struct {
    uint32_t payload_length;   /* bytes after this header */
    uint32_t op;
    uint32_t request_id;
    int32_t  status;           /* a df_status; 0 in a request */
} df_devbridge_message;

#ifdef __cplusplus
}
#endif

#endif /* DF_DEVBRIDGE_H */

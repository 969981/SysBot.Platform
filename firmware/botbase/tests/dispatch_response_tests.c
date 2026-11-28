#define _POSIX_C_SOURCE 200809L
#include "dispatcher.h"
#include "response.h"
#include "wire.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>
#include <unistd.h>

bool usb = true;
static uint8_t output[128];
static size_t output_size;
static int writes;
static const char* called;
void botbase_usb_reply_bytes(const void* data, size_t size)
{
    assert(size <= sizeof(output));
    output_size = size;
    if (size) memcpy(output, data, size);
    ++writes;
}

/* Link the real registry, dispatcher and response code against host handlers.
 * This verifies dispatch and encoding, not libnx game/device behavior. */
static int mock(const char* name, int argc)
{
    called = name;
    if (strcmp(name, "getTitleID") == 0 && argc == 1) response_hex64(UINT64_C(0x0100000000000001));
    return 0;
}
#define BOTBASE_COMMAND(name, domain, reply) int command_##name(int argc, char** argv) { (void)argv; return mock(#name, argc); }
#include "command_registry.def"
#undef BOTBASE_COMMAND

static void check_dispatch(const char* name, int expects)
{
    char* argv[] = {(char*)name};
    writes = 0;
    output_size = 0;
    called = NULL;
    assert(argmain(1, argv) == 0);
    assert(called && strcmp(called, name) == 0);
    assert(botbase_expects_reply(name) == (expects != 0));
    assert(writes == expects);
}
int main(void)
{
#define BOTBASE_COMMAND(name, domain, reply) check_dispatch(#name, reply);
#include "command_registry.def"
#undef BOTBASE_COMMAND
    char* unknown[] = {"invalidCommand"};
    writes = 0;
    called = NULL;
    assert(argmain(1, unknown) == 0 && !called && writes == 0);

    char* title[] = {"getTitleID"};
    assert(argmain(1, title) == 0 && writes == 1 && output_size == 8);
    assert(output[0] == 1 && output[7] == 1);
    response_begin(); writes = 0;
    response_freeze_count(10);
    assert(response_emitted() && writes == 1 && output_size == 4 && output[0] == 10);
    response_begin(); writes = 0;
    response_clock_status(0);
    assert(writes == 1 && output_size == 2 && output[0] == 0);
    response_begin(); writes = 0;
    response_text_fixed("2.5", 4);
    assert(writes == 1 && output_size == 4 && memcmp(output, "2.5", 4) == 0);

    usb = false;
    FILE* capture = tmpfile();
    assert(capture);
    fflush(stdout);
    int previous = dup(STDOUT_FILENO);
    assert(previous >= 0 && dup2(fileno(capture), STDOUT_FILENO) >= 0);
    argmain(1, title);
    char* bad[] = {"peek"};
    argmain(1, bad);
    char* mutation[] = {"poke"};
    argmain(1, mutation);
    response_freeze_count(10);
    fflush(stdout);
    assert(dup2(previous, STDOUT_FILENO) >= 0);
    close(previous);
    rewind(capture);
    char text[128] = {0};
    size_t n = fread(text, 1, sizeof(text)-1, capture);
    fclose(capture);
    assert(n == strlen("0100000000000001\n\n0A\n"));
    assert(strcmp(text, "0100000000000001\n\n0A\n") == 0);
    puts("55 registry entries and TCP/USB response checks passed");
    return 0;
}

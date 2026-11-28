#include "wire.h"
#include <assert.h>
#include <string.h>
#include <stdio.h>

int parseArgs(char*, int (*)(int,char**));
static int check_tokens(int argc, char** argv)
{
    assert(argc == 3);
    assert(strcmp(argv[0], "peek") == 0);
    assert(strcmp(argv[1], "0x10") == 0);
    assert(strcmp(argv[2], "2") == 0);
    return 7;
}

static void test_tcp_lines(void)
{
    char line[BOTBASE_LINE_CAP];size_t used=0,n=0;
    const char* chunk="getVersion\r";
    assert(botbase_line_append(line,&used,chunk,strlen(chunk),&n)==BOTBASE_LINE_MORE && n==strlen(chunk));
    chunk="\npeek 0x10 2\nclick A\r\n";
    assert(botbase_line_append(line,&used,chunk,strlen(chunk),&n)==BOTBASE_LINE_READY && n==1 && !strcmp(line,"getVersion"));
    chunk+=n;used=0;
    assert(botbase_line_append(line,&used,chunk,strlen(chunk),&n)==BOTBASE_LINE_READY && !strcmp(line,"peek 0x10 2"));
    chunk+=n;used=0;
    assert(botbase_line_append(line,&used,chunk,strlen(chunk),&n)==BOTBASE_LINE_READY && !strcmp(line,"click A") && n==strlen(chunk));
    used=0;assert(botbase_line_append(line,&used,"\n",1,&n)==BOTBASE_LINE_INVALID);
    used=0;assert(botbase_line_append(line,&used,"x\0y\n",4,&n)==BOTBASE_LINE_INVALID);
    used=0;assert(botbase_line_append(line,&used,"x\ry\n",4,&n)==BOTBASE_LINE_INVALID);
    char large[BOTBASE_LINE_CAP];memset(large,'A',sizeof(large));
    used=0;assert(botbase_line_append(line,&used,large,BOTBASE_LINE_CAP-3,&n)==BOTBASE_LINE_MORE);
    assert(botbase_line_append(line,&used,"\n",1,&n)==BOTBASE_LINE_READY && used==BOTBASE_LINE_CAP-3);
    used=0;assert(botbase_line_append(line,&used,large,BOTBASE_LINE_CAP-1,&n)==BOTBASE_LINE_INVALID);
    /* Separate line state survives interleaved fragments. */
    char other[BOTBASE_LINE_CAP];size_t u2=0;used=0;
    assert(botbase_line_append(line,&used,"peek ",5,&n)==BOTBASE_LINE_MORE);
    assert(botbase_line_append(other,&u2,"click B\n",8,&n)==BOTBASE_LINE_READY && !strcmp(other,"click B"));
    assert(botbase_line_append(line,&used,"0x10 2\n",7,&n)==BOTBASE_LINE_READY && !strcmp(line,"peek 0x10 2"));
}
int main(void)
{
    test_tcp_lines();
    size_t payload = 0;
    uint8_t header[4] = {12,0,0,0};
    assert(botbase_usb_request_size(header, &payload) && payload == 10);
    header[0] = 2;
    assert(!botbase_usb_request_size(header, &payload));
    memset(header, 0xff, sizeof(header));
    assert(!botbase_usb_request_size(header, &payload));
    assert(botbase_response_header(8, header));
    assert(header[0] == 8 && header[1] == 0 && header[2] == 0 && header[3] == 0);
    assert(botbase_response_header(0, header));
    assert(!botbase_response_header((uint64_t)BOTBASE_RESPONSE_CAP + 1, header));
    assert(botbase_valid_payload("getVersion", 10));
    assert(!botbase_valid_payload("foo\n", 4));
    assert(!botbase_valid_payload("", 0));
    assert(botbase_expects_reply("peekMain 0x10 2"));
    assert(botbase_expects_reply(" getCapabilities"));
    assert(!botbase_expects_reply("pokeMain 0x10 0x01"));
    assert(!botbase_expects_reply("getVersionExtra"));
    char line[] = "peek  0x10 2\r\n";
    assert(parseArgs(line, check_tokens) == 7);
    assert(strcmp(line, "peek  0x10 2\r\n") == 0);
    uint64_t result;
    assert(botbase_add_offset(100, -8, &result) && result == 92);
    assert(!botbase_add_offset(0, -1, &result));
    assert(!botbase_add_offset(UINT64_MAX, 1, &result));
    assert(botbase_add_offset(UINT64_C(1) << 63, INT64_MIN, &result) && result == 0);
    puts("wire, tokenizer and offset checks passed");
    return 0;
}

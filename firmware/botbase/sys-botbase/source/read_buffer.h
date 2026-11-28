#ifndef BOTBASE_READ_BUFFER_H
#define BOTBASE_READ_BUFFER_H
#include <stddef.h>
#define READ_BUFFER_CAP (64u * 1024u)
void* read_buffer_acquire(size_t size);
void read_buffer_release(void* data, size_t size);
#endif
